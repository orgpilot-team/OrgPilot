using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.RunOrchestration;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.Acceptance;

// The selected reference KPI is executed by both the real Worker and the
// independent SQLite reference oracle. Only the extra late and current-day
// orders are synthetic; the baseline config and first two drops are read-only.
internal static class RestatementRebuildChecks
{
    internal static async Task RunAsync(string dataDirectory, string archiveDirectory,
        string workerConnection, string parityConnection, string apiConnection)
    {
        using var activity = new Activity("acceptance.restatement-rebuild").Start();
        var archive = new FileSystemArchive(archiveDirectory);
        await using var services = new ServiceCollection().AddDailyKpiProcessing(workerConnection)
            .AddSingleton<IProtectedFileArchive>(archive).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<DailyKpiProcessor>();
        var store = scope.ServiceProvider.GetRequiredService<ISnapshotStore>();
        var calculator = scope.ServiceProvider.GetRequiredService<KpiCalculator>();
        var query = scope.ServiceProvider.GetRequiredService<IKpiReadQuery>();
        var cutoff = new DateOnly(2026, 7, 23);
        var initial = await processor.IngestAsync(dataDirectory, 0, cutoff);
        var first = await processor.IngestAsync(dataDirectory, 1, cutoff);
        var active = ConfigurationVersionReader.References(ConfigurationVersionReader.Select(2, []));
        var prepared = await processor.PrepareAsync(dataDirectory, 2, cutoff, active, [initial, first]);
        var original = prepared.Projection;
        var definition = prepared.Baseline.Single(kpi => kpi.KpiId == "K_ORG_ORDERS");
        var originalFactHash = IntakeFingerprint.Of(original.Snapshot.Facts);
        var expectedCount = original.Snapshot.Facts.Count(fact => fact.Source == "orders" && fact.EffectiveDate == cutoff);
        var originalRun = await CalculateCheckedAsync(original);
        Require(expectedCount > 0 && Value(originalRun) == expectedCount,
            "Original Worker snapshot counts the actual registered orders in its pinned source drop");

        var temporary = Directory.CreateTempSubdirectory("orgpilot-late-data-");
        try
        {
            var drop = Path.Combine(temporary.FullName, "drops", "day_002");
            Directory.CreateDirectory(drop);
            var suffix = Guid.NewGuid().ToString("N");
            const string header = "order_id,created_at,channel,city,category,items,order_value_toman,customer_id,campaign_id,promised_by";
            await File.WriteAllTextAsync(Path.Combine(drop, "orders.csv"), header + "\n" +
                $"TEST_LATE_{suffix},2026-07-23 10:00:00,web,Tehran,category,1,100,C1,,2026-07-24 10:00:00\n" +
                $"TEST_CURRENT_{suffix},2026-07-24 10:00:00,web,Tehran,category,1,100,C1,,2026-07-25 10:00:00\n");
            await File.WriteAllTextAsync(Path.Combine(drop, "manifest.json"), JsonSerializer.Serialize(new
            {
                drop_day = 2, date = "2026-07-24",
                files = new Dictionary<string, int> { ["orders.csv"] = 2 }
            }));
            var late = await processor.IngestAsync(temporary.FullName, 2, cutoff.AddDays(1));
            Require(late.Facts.Count == 2 && ReplayRestatementRunner.AffectedFrom([initial, first],
                    late, cutoff.AddDays(1)) == cutoff &&
                ReplayRestatementRunner.AffectedFrom([initial, first],
                    late with { Facts = late.Facts.Where(fact => fact.EffectiveDate > cutoff).ToArray() },
                    cutoff.AddDays(1)) is null &&
                ReplayRestatementRunner.AffectedFrom([initial, first],
                    late with { Facts = first.Facts.Take(1).ToArray() }, cutoff.AddDays(1)) is null,
                "Worker selects a new historical effective date, not a duplicate or current-day-only record");

            var corrected = await processor.RestateAsync(original.Snapshot.Id, [initial, first, late], default);
            var correctedRun = await CalculateCheckedAsync(corrected);
            Require(corrected.Snapshot.Id != original.Snapshot.Id &&
                corrected.Snapshot.ReportDay == original.Snapshot.ReportDay &&
                corrected.Snapshot.Cutoff == cutoff &&
                corrected.Snapshot.Versions.Restatement == new HistoricalKnowledge(original.Snapshot.Id, 2) &&
                IntakeFingerprint.Of(corrected.Snapshot.Versions with { Restatement = null }) ==
                    IntakeFingerprint.Of(original.Snapshot.Versions) &&
                corrected.Snapshot.BatchIds.SequenceEqual([initial.Id, first.Id, late.Id]),
                "Historical reconstruction extends only knowledge and preserves every original configuration pin");
            Require(Value(correctedRun) == expectedCount + 1 &&
                correctedRun.QueryId != originalRun.QueryId &&
                corrected.Snapshot.Facts.All(fact => fact.EffectiveDate <= cutoff),
                "Real PostgreSQL and SQLite calculations include the late order but exclude the future order");
            var reread = await store.ReadAsync(original.Snapshot.Id);
            Require(reread.Versions.Restatement is null &&
                IntakeFingerprint.Of(reread.Facts) == originalFactHash &&
                Value(await calculator.CalculateAsync(await processor.ReloadAsync(reread.Id), definition.Id)) ==
                    expectedCount,
                "The original persisted snapshot and original KPI remain immutable");
            var retry = await processor.RestateAsync(original.Snapshot.Id, [initial, first, late], default);
            Require(retry.Snapshot.Id == corrected.Snapshot.Id &&
                Value(await calculator.CalculateAsync(retry, definition.Id)) == expectedCount + 1,
                "Repeating reconstruction recovers the identical snapshot and KPI result");

            var rejected = false;
            try
            {
                await processor.RestateAsync(original.Snapshot.Id, [initial, late], default);
            }
            catch (InvalidDataException)
            {
                rejected = true;
            }
            Require(rejected, "Worker rejects a restatement that omits a pinned historical batch");
            await ReplayRestatementChainChecks.RunAsync(dataDirectory, workerConnection, parityConnection,
                apiConnection, archive, prepared, corrected, [initial, first, late],
                await PinnedDrop.PinAsync(temporary.FullName, 2, archive, default), expectedCount);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }

        async Task<KpiRun> CalculateCheckedAsync(ProjectionData projection)
        {
            await using var view = await archive.OpenVerifiedAsync(projection.Snapshot.Versions.Sources!.ReferenceViews);
            using var reader = new StreamReader(view);
            await using var oracle = new SqliteReferenceOracle();
            await oracle.InitializeAsync(projection, await reader.ReadToEndAsync());
            var expected = await oracle.QueryAsync(definition, cutoff);
            var actual = await query.ExecuteCandidateAsync(projection, definition);
            var receipt = ParityCheck.Compare(projection, definition, expected, actual);
            if (!receipt.Passed)
                throw new InvalidDataException("Selected restatement KPI disagrees with the reference oracle.");
            await ParityCheck.PersistAsync(parityConnection, receipt);
            return await calculator.CalculateAsync(projection, definition.Id);
        }

        decimal Value(KpiRun run) => run.Points.Single(point => point.Date == cutoff && point.Dimension is null).Value
            ?? throw new InvalidDataException("Expected a measured order count.");
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
            throw new InvalidDataException(name);
        Console.WriteLine("PASS " + name);
    }
}
