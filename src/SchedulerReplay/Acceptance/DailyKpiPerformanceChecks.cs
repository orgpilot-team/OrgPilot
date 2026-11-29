using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.Acceptance;

// Run against an isolated copy of an accepted database. Historical intake and
// definition parity are prerequisites; SQLite is never part of a product day.
internal static class DailyKpiPerformanceChecks
{
    public static async Task<int> RunAsync(string dataDirectory, string archiveDirectory,
        string workerConnection, string snapshotId)
    {
        var archive = new FileSystemArchive(archiveDirectory);
        await using var services = new ServiceCollection().AddDailyKpiProcessing(workerConnection)
            .AddSingleton<IProtectedFileArchive>(archive).BuildServiceProvider();
        await using var seedScope = services.CreateAsyncScope();
        var seed = await seedScope.ServiceProvider.GetRequiredService<ISnapshotStore>().ReadReferenceAsync(snapshotId);
        if (seed.Versions.Sources is null || seed.BatchIds.Count != seed.ReportDay)
        {
            throw new InvalidDataException("Benchmark requires an accepted snapshot with archived inputs and daily intake.");
        }

        string? previousHash = null;
        var failed = 0;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            var timer = Stopwatch.StartNew();
            var timings = new SortedDictionary<string, double>(StringComparer.Ordinal);
            await using var scope = services.CreateAsyncScope();
            var batches = scope.ServiceProvider.GetRequiredService<IIngestionBatchStore>();
            var calculator = scope.ServiceProvider.GetRequiredService<KpiCalculator>();
            var processor = scope.ServiceProvider.GetRequiredService<DailyKpiProcessor>();
            var latest = await processor.IngestAsync(dataDirectory, seed.ReportDay - 1, seed.Cutoff);
            if (!seed.BatchIds.Contains(latest.Id, StringComparer.Ordinal))
            {
                throw new InvalidDataException("Benchmark data differs from the accepted snapshot.");
            }

            var history = await batches.ReadManyAsync(seed.BatchIds.ToArray());
            timings.Add("IntakeAndHistorySeconds", timer.Elapsed.TotalSeconds);

            var active = await scope.ServiceProvider.GetRequiredService<ActiveConfigurationReader>()
                .ReadAsync(seed.ReportDay, default);
            var prepared = await processor.PrepareAsync(dataDirectory, seed.ReportDay, seed.Cutoff, active, history);
            var projection = prepared.Projection;
            var snapshot = projection.Snapshot;
            if (snapshot.Id != snapshotId)
            {
                throw new InvalidDataException("Benchmark did not reproduce the accepted snapshot.");
            }

            var versions = snapshot.Versions.KpiVersions
                ?? throw new InvalidDataException("Benchmark has no pinned KPI definitions.");
            timings.Add("SnapshotAndProjectionSeconds", timer.Elapsed.TotalSeconds - timings.Values.Sum());

            var results = new List<object>();
            foreach (var version in versions.OrderBy(version => version.KpiId, StringComparer.Ordinal))
            {
                var queryTimer = Stopwatch.StartNew();
                var run = await calculator.CalculateAsync(projection, version.DefinitionId);
                results.Add(new
                {
                    run.KpiId,
                    run.QueryId,
                    run.ResultHash
                });
                Console.WriteLine(FormattableString.Invariant(
                    $"TIMING attempt={attempt} {run.KpiId}: {queryTimer.Elapsed.TotalSeconds:F3}s"));
            }
            timer.Stop();
            timings.Add("KpiSeconds", timer.Elapsed.TotalSeconds - timings.Values.Sum());
            var resultHash = IntakeFingerprint.Of(results);
            var passed = timer.Elapsed <= TimeSpan.FromMinutes(5) &&
                (previousHash is null || previousHash == resultHash) && results.Count == versions.Count;
            if (!passed)
            {
                failed++;
            }

            previousHash = resultHash;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                Check = "DailyKpiProcessing",
                Attempt = attempt,
                Passed = passed,
                seed.ReportDay,
                seed.Cutoff,
                SnapshotId = snapshot.Id,
                Facts = snapshot.Facts.Count,
                Definitions = results.Count,
                ResultHash = resultHash,
                ElapsedSeconds = timer.Elapsed.TotalSeconds,
                BudgetSeconds = 300,
                Timings = timings,
                Processors = Environment.ProcessorCount
            }));
        }
        Console.WriteLine($"Daily KPI processing checks: Passed: {2 - failed}, Failed: {failed}, Skipped: 0");
        return failed == 0 ? 0 : 1;
    }
}
