using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.RunOrchestration;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.Acceptance;

// One representative historical day, not the final 90-day evaluation.
// Real Worker reconstruction and Backend publication with deterministic
// schema-valid text replacing the live Writer model.
internal static class ReplayRestatementChainChecks
{
    internal static async Task RunAsync(string dataDirectory, string workerConnection, string parityConnection,
        string apiConnection, IProtectedFileArchive archive, PreparedKpiDay original, ProjectionData expectedCorrection,
        IReadOnlyList<IngestionBatch> history, PinnedDrop lateDrop, decimal originalOrders)
    {
        using var activity = new Activity("acceptance.restatement-chain").Start();
        var settings = new ConfigurationBuilder().Build();
        await using var services = new ServiceCollection().AddDailyKpiProcessing(workerConnection)
            .AddDailyAnalyticsProcessing(workerConnection)
            .AddSingleton<IConfiguration>(settings)
            .AddSingleton(archive).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<DailyKpiProcessor>();
        var calculator = scope.ServiceProvider.GetRequiredService<IKpiReadQuery>();
        var analytics = scope.ServiceProvider.GetRequiredService<DailyAnalyticsProcessor>();
        var batches = scope.ServiceProvider.GetRequiredService<IIngestionBatchStore>();
        await using var worker = NpgsqlDataSource.Create(workerConnection);
        await using var api = NpgsqlDataSource.Create(apiConnection);
        await using var fixture = NpgsqlDataSource.Create(parityConnection);

        // A definition with no population on the first day cannot receive a
        // passing parity receipt. Certify those definitions against the known
        // populated reference cutoff, using the independent SQLite oracle.
        ParityReceipt? thresholdReceipt = null;
        var pending = await CertifyAsync(original.Projection, original.Baseline, allowEmpty: true);
        if (pending.Count > 0)
        {
            Console.WriteLine($"Certifying {pending.Count} initially unpopulated KPI definitions on the reference cutoff");
            var reference = await processor.PrepareAsync(dataDirectory, 91, new DateOnly(2026, 10, 20),
                ConfigurationVersionReader.References(ConfigurationVersionReader.Select(91, [])));
            await CertifyAsync(reference.Projection, pending, allowEmpty: false);
        }
        Require(true, "Every pinned KPI definition is eligible through independent PostgreSQL/SQLite parity");

        // Exercise actual configuration and threshold registration against a genuine
        // certified baseline in the regular CI path. Do not repeat all parity queries
        // or silently rely on the optional --check-configuration CLI switch.
        var configurationOptions = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(configurationOptions, apiConnection);
        var thresholdBase = original.Baseline.Single(definition => definition.KpiId == "K_ORG_ONTIME");
        ConfigurationVersionReferences thresholdVersions;
        await using (var configurationDb = new ConfigurationDbContext(configurationOptions.Options))
        {
            thresholdVersions = await ConfigurationChecks.RunAsync(configurationDb, apiConnection, 2,
                thresholdBase, thresholdReceipt ?? throw new InvalidDataException("Certified threshold fixture is absent."),
                scope.ServiceProvider.GetRequiredService<IKpiRegistry>());
        }

        // Use the exact D+1 references resolved from the approved fixture, not a fabricated
        // proof or a fresh parity receipt. The configuration fixture itself was rolled back.
        var thresholdRef = thresholdVersions.KpiVersions.Single(v => v.KpiId == thresholdBase.KpiId);
        var thresholdPrepared = await processor.PrepareAsync(dataDirectory, 3,
            original.Projection.Snapshot.Cutoff.AddDays(1), thresholdVersions, history);
        var pinnedThreshold = thresholdPrepared.Projection.Snapshot.Versions.KpiVersions!
            .Single(v => v.KpiId == thresholdBase.KpiId);
        Require(pinnedThreshold == thresholdRef && thresholdRef.ThresholdProof is not null,
            "D+1 Worker snapshot pins the approved operational definition and its certified proof");
        var kpiCalculator = scope.ServiceProvider.GetRequiredService<KpiCalculator>();
        var nativeRef = thresholdVersions.KpiVersions.Single(v => v.KpiId == "P_NATIVE_SESSIONS");
        // Pure pinning boundary: a disabled additional definition is excluded from new
        // calculation pins, but the active configuration keeps its immutable reference.
        var disabledReferences = thresholdVersions with
        {
            KpiVersions = thresholdVersions.KpiVersions.Select(v => v.KpiId == nativeRef.KpiId
                ? v with { Disabled = true } : v).ToArray()
        };
        var disabledPins = SnapshotVersionPinning.Create(3,
            thresholdPrepared.Projection.Snapshot.Versions.Sources!, thresholdPrepared.Baseline, disabledReferences);
        Require(disabledPins.KpiVersions!.All(v => v.KpiId != nativeRef.KpiId) &&
            disabledPins.ActiveConfiguration!.KpiVersions.Single(v => v.KpiId == nativeRef.KpiId).Disabled &&
            pinnedThreshold == disabledPins.KpiVersions!.Single(v => v.KpiId == thresholdBase.KpiId),
            "Availability pinning excludes disabled native calculations without rewriting other KPI pins");
        var nativeRun = await kpiCalculator.CalculateAsync(thresholdPrepared.Projection, nativeRef.DefinitionId);
        var nativeDefinition = await scope.ServiceProvider.GetRequiredService<IKpiRegistry>().ReadAsync(nativeRef.DefinitionId);
        var expectedNative = KpiQuery.CreateRun(thresholdPrepared.Projection, nativeDefinition,
            await calculator.ExecuteCandidateAsync(thresholdPrepared.Projection, nativeDefinition));
        Require(nativeRun.DefinitionId == nativeRef.DefinitionId &&
            nativeRun.Points.SequenceEqual(expectedNative.Points) && nativeRun.ResultHash == expectedNative.ResultHash &&
            nativeDefinition.ReferenceSql == "" && nativeDefinition.DictionaryHash == NativeKpiSql.Policy,
            "Real Worker calculates an approved product-native SQL definition on pinned project data");
        await kpiCalculator.RecheckForReportAsync(thresholdPrepared.Projection, nativeRun, default);
        var thresholdRun = await kpiCalculator.CalculateAsync(thresholdPrepared.Projection, thresholdRef.DefinitionId);
        var baselineRun = KpiQuery.CreateRun(thresholdPrepared.Projection, thresholdBase,
            await calculator.ExecuteCandidateAsync(thresholdPrepared.Projection, thresholdBase));
        Require(thresholdRun.DefinitionId == thresholdRef.DefinitionId &&
            thresholdRun.Sql == baselineRun.Sql && thresholdRun.Points.SequenceEqual(baselineRun.Points) &&
            thresholdRun.ResultHash == baselineRun.ResultHash && thresholdRun.QueryId != baselineRun.QueryId,
            "Real Worker executes a pinned threshold derivative with identical SQL results and distinct lineage");
        await kpiCalculator.RecheckForReportAsync(thresholdPrepared.Projection, thresholdRun, default);
        var unpinnedRejected = false;
        try
        {
            await kpiCalculator.CalculateAsync(original.Projection, thresholdRef.DefinitionId);
        }
        catch (InvalidDataException)
        {
            unpinnedRejected = true;
        }
        Require(unpinnedRejected, "Historical snapshot cannot calculate an unpinned operational derivative");

        var replay = "restatement-chain-" + Guid.NewGuid().ToString("N");
        var historicalId = replay + "-day-1";
        var correctionId = replay + "-day-2";
        var originalSnapshot = original.Projection.Snapshot;
        var cutoff = originalSnapshot.Cutoff;
        var runs = await processor.CalculateAsync(original.Projection);
        var daily = await analytics.BuildReplayAsync(original.Projection, runs, null, replay, default);
        Require(daily.Reports.Count > 0 && daily.SnapshotId == originalSnapshot.Id,
            "Real Worker builds the original canonical reports and scoped projections");

        // Register deterministic stage receipts on a disposable CI run;
        // the actual reconstruction runner below produces its own receipt.
        await using (var seed = fixture.CreateCommand("""
            INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
            VALUES(@original,@replay,1,jsonb_build_object('Cutoff',@cutoff::date),
                clock_timestamp()+interval '5 minutes','succeeded','fixture'),
                (@correction,@replay,2,jsonb_build_object('Cutoff',@next::date),
                clock_timestamp()+interval '5 minutes','succeeded','fixture');
            INSERT INTO run_control.jobs(run_id,stage,sequence,state,result)
            VALUES(@original,'snapshot',1,'succeeded',@snapshot),
                (@original,'report-evidence',3,'succeeded',@analytics);
            """))
        {
            seed.Parameters.AddWithValue("original", historicalId);
            seed.Parameters.AddWithValue("correction", correctionId);
            seed.Parameters.AddWithValue("replay", replay);
            seed.Parameters.AddWithValue("cutoff", cutoff);
            seed.Parameters.AddWithValue("next", cutoff.AddDays(1));
            seed.Parameters.AddWithValue("snapshot", originalSnapshot.Id);
            seed.Parameters.AddWithValue("analytics", daily.Id);
            await seed.ExecuteNonQueryAsync();
        }

        var schemas = new SubmissionSchemas(dataDirectory);
        var reports = new PostgreSqlScheduledReportStore(api);
        var gateway = new PostgreSqlScopedQuery(api);
        var evidence = new ReportEvidenceService(new ManagerIdentityResolver([]), new AccessPolicy(), gateway,
            new AuditService(new PostgreSqlAuditStore(api)));
        var publisher = new ReportPublisher(api, schemas, evidence);
        var trace = ActivityTraceId.CreateRandom().ToHexString();
        var output = Directory.CreateTempSubdirectory("orgpilot-restatement-chain-");
        try
        {
            var exporter = new SubmissionExporter(schemas, new SubmissionDirectory(output.FullName),
                new PostgreSqlSubmissionReceiptStore(api));
            var originals = (await reports.ReadReportsAsync(historicalId, default)).ToArray();
            Require(originals.Length == daily.Reports.Count && originals.All(row => row.ExpectedManagers == originals.Length),
                "The Backend reads all original manager reports from the actual Worker receipt");
            var published = new Dictionary<string, (ScheduledReport Report, PublishedReportVersion Version, string Path)>();
            foreach (var row in originals)
            {
                var numbers = await ReadAsync(row);
                if (row.ScopeId == "ORG")
                    Require(OrderCount(numbers) == originalOrders, "Original senior report proves the actual order count");
                var version = await publisher.PublishAsync(historicalId, row, Brief(row, numbers, false), trace, numbers, default);
                await exporter.ExportBriefAsync("canonical-report/" + row.Id, row.ReportDay, row.ActorId,
                    version.Payload, version.TraceId, numbers, default);
                var path = Path.Combine(output.FullName, "briefs", $"day_{row.ReportDay:D3}", row.ActorId + ".json");
                published.Add(row.ActorId, (row, version, path));
            }
            Require((await reports.ReadReportsAsync(historicalId, default)).All(row => row.Exported),
                "Original formal reports are published and atomically exported for every recipient");

            var correction = new ReplayRun(correctionId, replay, 2, cutoff.AddDays(1), cutoff.AddDays(2),
                lateDrop, originalSnapshot.Versions.Sources!,
                ConfigurationVersionReader.References(ConfigurationVersionReader.Select(3, [])),
                history.Take(2).Select(batch => batch.Id).ToArray(), daily.Id, null, [], true);
            var runner = new ReplayRestatementRunner(worker, batches, processor, analytics);
            await runner.RebuildAsync(correction, history[^1].Id, default);
            var rows = await reports.ReadRestatementsAsync(correctionId, default);
            Require(rows.Count == originals.Length &&
                await reports.ExpectedRestatementsAsync(correctionId, default) == originals.Length &&
                rows.All(row => row.Report.Snapshot.Id == expectedCorrection.Snapshot.Id &&
                    row.OriginalRef == published[row.Report.ActorId].Version.VersionRef &&
                    row.PreviousRef == row.OriginalRef && !row.Report.Exported),
                "Actual Worker reconstruction receipt yields complete Backend restatement coverage and immutable original lineage");
            foreach (var row in rows)
            {
                var numbers = await ReadAsync(row.Report);
                if (row.Report.ScopeId == "ORG")
                {
                    Require(OrderCount(numbers) == originalOrders + 1,
                        "Corrected senior report proves the extra late order without the future order");
                }
                var version = await publisher.PublishAsync(correctionId, row.Report,
                    Brief(row.Report, numbers, true), trace, numbers, default, row.PreviousRef);
                Require(version.Hash != published[row.Report.ActorId].Version.Hash,
                    "Corrected version has distinct validated bytes for " + row.Report.ActorId);
            }
            await runner.RebuildAsync(correction, history[^1].Id, default);
            Require((await reports.ReadRestatementsAsync(correctionId, default)).All(row => row.Report.Exported) &&
                await reports.ExpectedRestatementsAsync(correctionId, default) == originals.Length,
                "A retry of the actual reconstruction preserves its receipt and every corrected publication");
            foreach (var entry in published.Values)
            {
                Require(await publisher.ReadAsync(historicalId, entry.Report.Id, default) == entry.Version &&
                    await File.ReadAllTextAsync(entry.Path) == entry.Version.Payload,
                    "Original formal publication and file remain unchanged for " + entry.Report.ActorId);
            }
        }
        finally
        {
            output.Delete(recursive: true);
        }

        async Task<IReadOnlyList<KpiDefinition>> CertifyAsync(ProjectionData projection,
            IReadOnlyList<KpiDefinition> definitions, bool allowEmpty)
        {
            await using var view = await archive.OpenVerifiedAsync(projection.Snapshot.Versions.Sources!.ReferenceViews);
            using var reader = new StreamReader(view);
            await using var oracle = new SqliteReferenceOracle();
            await oracle.InitializeAsync(projection, await reader.ReadToEndAsync());
            var missing = new List<KpiDefinition>();
            foreach (var definition in definitions)
            {
                var reference = await oracle.QueryAsync(definition, projection.Snapshot.Cutoff);
                var product = await calculator.ExecuteCandidateAsync(projection, definition);
                if (allowEmpty && reference.Count == 0 && product.Count == 0)
                {
                    missing.Add(definition);
                    continue;
                }
                var parity = ParityCheck.Compare(projection, definition, reference, product);
                if (!parity.Passed)
                    throw new InvalidDataException("Restatement chain parity failed for " + definition.KpiId +
                        ": " + string.Join(",", parity.Differences.Take(4)));
                await ParityCheck.PersistAsync(parityConnection, parity);
                if (definition.KpiId == "K_ORG_ONTIME")
                {
                    thresholdReceipt = parity;
                }
            }
            return missing;
        }

        async Task<IReadOnlyList<ReportEvidenceNumber>> ReadAsync(ScheduledReport row)
        {
            var read = await evidence.ReadForActorAsync(new(row.ActorId), row.Snapshot, row.ScopeId, row.Id, null, default);
            return read.Evidence?.Numbers ?? throw new InvalidDataException("Worker report is not authorized for its recipient.");
        }

        static decimal OrderCount(IReadOnlyList<ReportEvidenceNumber> numbers) =>
            numbers.Single(number => number.Measure == "K_ORG_ORDERS" && number.ScopeId == "ORG" &&
                number.DimensionValue is null).Value;

        static string Brief(ScheduledReport report, IReadOnlyList<ReportEvidenceNumber> numbers, bool corrected) =>
            JsonSerializer.Serialize(new
            {
                report_day = report.ReportDay,
                manager_id = report.ActorId,
                items = Array.Empty<object>(),
                numbers = numbers.Select(number => new
                {
                    kpi_id = number.Measure, entity_id = number.ScopeId, dim = number.DimensionValue ?? "",
                    kpi_date = number.Period, value = number.Value, query_id = number.SourceQueryId
                }),
                data_issues = Array.Empty<object>(),
                text_fa = corrected ? "بازنگری آزمایشی بر اساس داده دیررس معتبر" : "گزارش آزمایشی بر اساس شواهد ثبت شده"
            });
    }

    private static void Require(bool result, string name)
    {
        if (!result) throw new InvalidDataException(name);
        Console.WriteLine("PASS " + name);
    }
}
