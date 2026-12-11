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
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.Acceptance;

// A disposable browser integration fixture, NOT product initialization or the
// sequential evaluation replay. The real dataset, Worker and independent
// reference SQL are used; only the test organization approval and run schedule
// are seeded. The browser provisions its accounts through the actual API.
internal static class WorkflowBrowserFixtureChecks
{
    internal static async Task RunAsync(string dataDirectory, string archiveDirectory,
        string workerConnection, string parityConnection, string apiConnection, string fixtureConnection)
    {
        using var activity = new Activity("acceptance.workflow-browser-fixture").Start();
        await using var fixture = NpgsqlDataSource.Create(fixtureConnection);
        await using (var guard = fixture.CreateCommand("""
            SELECT NOT EXISTS (SELECT 1 FROM scoped_evidence.projections)
               AND NOT EXISTS (SELECT 1 FROM snapshots.snapshots)
               AND NOT EXISTS (SELECT 1 FROM configuration.candidates)
               AND NOT EXISTS (SELECT 1 FROM configuration.first_install)
               AND NOT EXISTS (SELECT 1 FROM identity_access.manager_bindings)
               AND NOT EXISTS (SELECT 1 FROM run_control.runs)
            """))
            Require(await guard.ExecuteScalarAsync() is true, "Browser fixture requires an empty disposable analytical installation");

        var archive = new FileSystemArchive(archiveDirectory);
        await using var services = new ServiceCollection().AddDailyKpiProcessing(workerConnection)
            .AddDailyAnalyticsProcessing(workerConnection)
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton<IProtectedFileArchive>(archive).BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<DailyKpiProcessor>();
        var analytics = scope.ServiceProvider.GetRequiredService<DailyAnalyticsProcessor>();
        var registry = scope.ServiceProvider.GetRequiredService<IKpiRegistry>();
        var candidateQuery = scope.ServiceProvider.GetRequiredService<IKpiReadQuery>();
        var inputs = scope.ServiceProvider.GetRequiredService<PinnedWorkflowInputsReader>();
        var evidence = scope.ServiceProvider.GetRequiredService<IScopedEvidenceProjectionStore>();
        var batches = scope.ServiceProvider.GetRequiredService<IIngestionBatchStore>();

        var lastDay = new DateOnly(2026, 10, 20);
        var historicalDay = new DateOnly(2026, 9, 26);
        var baseline = await processor.PrepareAsync(dataDirectory, 91, lastDay,
            ConfigurationVersionReader.References(ConfigurationVersionReader.Select(91, [])));
        var baselineDefinitions = baseline.Baseline.ToDictionary(d => d.KpiId, StringComparer.Ordinal);
        string? documentKpiReceipt = null;
        // Certify using the original SQLite dictionary, not the browser payload.
        await using (var view = await archive.OpenVerifiedAsync(baseline.Projection.Snapshot.Versions.Sources!.ReferenceViews))
        using (var reader = new StreamReader(view))
        await using (var oracle = new SqliteReferenceOracle())
        {
            await oracle.InitializeAsync(baseline.Projection, await reader.ReadToEndAsync());
            foreach (var definition in baseline.Baseline)
            {
                var expected = await oracle.QueryAsync(definition, lastDay);
                var actual = await candidateQuery.ExecuteCandidateAsync(baseline.Projection, definition);
                var receipt = ParityCheck.Compare(baseline.Projection, definition, expected, actual);
                Require(receipt.Passed, "Independent KPI eligibility: " + definition.KpiId);
                await ParityCheck.PersistAsync(parityConnection, receipt);
                if (definition.KpiId == "K_ORG_ONTIME") documentKpiReceipt = receipt.Id;
            }
        }

        // Preserve the actual effective organization as of the selected latest
        // reference day. Only the test approval is manufactured; its ID is canonical.
        var organization = (await inputs.ReadAsync(baseline.Projection.Snapshot, baselineDefinitions, default)).Organization.Revision;
        var senior = organization.Managers.Single(m => m.ScopeId == "ORG");
        var unit = organization.Managers.Single(m => m.ScopeId == "U_SAL");
        Require(senior.Id == "M01" && unit.Id == "M02", "Expected reference manager assignments");
        var proposed = new ConfigurationCandidate("", CandidateKind.Organization, "ORG", 75, 76,
            senior.Id, "browser-acceptance:organization", JsonSerializer.Serialize(organization));
        var approved = proposed with { Id = ConfigurationFingerprint.Of(proposed) };
        var metric = baselineDefinitions["K_ORG_ONTIME"];
        var metricProposal = new ConfigurationCandidate("", CandidateKind.KpiDefinition, metric.KpiId, 75, 76,
            senior.Id, "browser-acceptance:document-kpi", JsonSerializer.Serialize(new KpiChange(metric.KpiId, metric.Id,
                documentKpiReceipt ?? throw new InvalidDataException("Missing independent document KPI certification."))));
        var metricApproved = metricProposal with { Id = ConfigurationFingerprint.Of(metricProposal) };
        // A genuine additional KPI pinned only in the latest fixture. Register
        // through the production registry and retain the actual validation proof.
        var nativeRegistry = new PostgreSqlManagedKpiRegistry(apiConnection, new PostgreSqlKpiCatalog(apiConnection));
        var nativeDraft = new ManagedKpiDraft("P_BROWSER_REFERENCE_SESSIONS", "ORG", "Browser sessions reference", "count",
            "SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date", 1, 20m, 18m, 15m, 2, 0);
        var native = await nativeRegistry.PreviewAsync(nativeDraft, senior.Id, null, null, default);
        await nativeRegistry.RegisterAsync(native, default);
        var nativeProposal = new ConfigurationCandidate("", CandidateKind.KpiDefinition, nativeDraft.KpiId, 75, 76,
            senior.Id, ProductManagedKpiChange.Prefix + "browser-fixture", JsonSerializer.Serialize(
                new ProductManagedKpiChange(nativeDraft.KpiId, native.Definition.Id, native.Proof, nativeDraft,
                    null, null, null, null, approved.Id, EvidenceProjectionVersion.Current)));
        var nativeApproved = nativeProposal with { Id = ConfigurationFingerprint.Of(nativeProposal) };
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(options, apiConnection);
        await using (var db = new ConfigurationDbContext(options.Options))
        {
            var store = new ConfigurationStore(db);
            Require(await store.SaveCandidateAsync(approved, default) == approved.Id, "Canonical test configuration is stored");
            await store.SaveApprovalAsync(new(approved.Id, senior.Id, 75, "isolated-browser-acceptance"), default);
            Require(await store.SaveCandidateAsync(metricApproved, default) == metricApproved.Id, "Certified decision KPI candidate is stored");
            await store.SaveApprovalAsync(new(metricApproved.Id, senior.Id, 75, "isolated-browser-acceptance"), default);
            Require(await store.SaveCandidateAsync(nativeApproved, default) == nativeApproved.Id, "Native fixture candidate preserves registry identity");
            await store.SaveApprovalAsync(new(nativeApproved.Id, senior.Id, 75, "isolated-browser-acceptance"), default);
            Require((await new ConfigurationVersionReader(db).ReadCurrentOrganizationAsync(92, default))?.Id == approved.Id,
                "Current organization uses the same canonical approved revision");
        }

        var original = await processor.PrepareAsync(dataDirectory, 67, historicalDay,
            ConfigurationVersionReader.References(ConfigurationVersionReader.Select(67, [])));
        var originalPin = original.Projection;
        var originalRuns = await processor.CalculateAsync(originalPin);
        var originalDefs = original.Baseline.ToDictionary(d => d.KpiId, StringComparer.Ordinal);
        var originalInputs = await inputs.ReadAsync(originalPin.Snapshot, originalDefs, default);
        var legacyStages = WorkflowReconstruction.Rebuild(originalPin.Snapshot, originalInputs.Stages, default);
        // Reproduce a pre-Control-Room installation by invoking the legacy
        // projection writer only. No deletion, UPDATE, or synthetic KPI rows.
        await evidence.SaveAsync(originalPin, originalDefs, originalRuns, legacyStages,
            originalInputs.Organization.Revision, default);
        var originalId = originalPin.Snapshot.Id;
        var priorHash = await ScopedHashAsync(originalId);
        await using var api = NpgsqlDataSource.Create(apiConnection);
        var gateway = new PostgreSqlScopedQuery(api);
        var projection = await gateway.ReadProjectionAsync(originalId, default)
            ?? throw new InvalidDataException("Legacy scoped projection missing.");
        var grant = new AccessPolicy().Authorize(new(senior.Id), projection,
            new(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, "ORG"))
            ?? throw new InvalidDataException("Legacy workflow grant missing.");
        Require((await gateway.ReadWorkflowControlAsync(grant, false, default)).Count == 0,
            "Older scoped snapshot has no manufactured Control Room data");
        Require(await analytics.RebuildWorkflowControlAsync(originalId), "Targeted rebuild creates the missing aggregate from persisted pinned KPI runs");
        var rebuilt = (await gateway.ReadWorkflowControlAsync(grant, false, default)).Single();
        Require(rebuilt.GetProperty("snapshot").GetProperty("id").GetString() == originalId &&
            rebuilt.GetProperty("workflows").GetArrayLength() == 3,
            "Aggregate without daily signal context survives the scoped reader document lifetime");
        Require(await analytics.RebuildWorkflowControlAsync(originalId), "Targeted rebuild is idempotent");
        Require(IntakeFingerprint.Of(rebuilt) == IntakeFingerprint.Of((await gateway.ReadWorkflowControlAsync(grant, false, default)).Single())
            && priorHash == await ScopedHashAsync(originalId),
            "Rebuild preserves the existing scoped hash and immutable aggregate on retry");
        await using (var noReports = fixture.CreateCommand("SELECT count(*) FROM report_evidence.daily_results"))
            Require(Convert.ToInt64(await noReports.ExecuteScalarAsync()) == 0, "Targeted rebuild does not publish or generate reports");

        var originalAnalytics = await analytics.BuildAsync(originalPin, originalRuns, null, [], default);
        var history = await batches.ReadManyAsync(originalPin.Snapshot.BatchIds.ToArray());
        var late = await processor.IngestAsync(dataDirectory, 67, historicalDay.AddDays(1));
        var replay = "workflow-browser-acceptance";
        var originalRun = replay + "-original";
        var correctionRun = replay + "-correction";
        await using (var seed = fixture.CreateCommand("""
            INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
            VALUES(@original,@replay,66,jsonb_build_object('Cutoff',@cutoff::date),
                clock_timestamp()+interval '5 minutes','succeeded','fixture'),
                (@correction,@replay,67,jsonb_build_object('Cutoff',@next::date),
                clock_timestamp()+interval '5 minutes','succeeded','fixture');
            INSERT INTO run_control.jobs(run_id,stage,sequence,state,result)
            VALUES(@original,'snapshot',1,'succeeded',@snapshot),
                (@original,'report-evidence',3,'succeeded',@analytics);
            """))
        {
            seed.Parameters.AddWithValue("original", originalRun);
            seed.Parameters.AddWithValue("correction", correctionRun);
            seed.Parameters.AddWithValue("replay", replay);
            seed.Parameters.AddWithValue("cutoff", historicalDay);
            seed.Parameters.AddWithValue("next", historicalDay.AddDays(1));
            seed.Parameters.AddWithValue("snapshot", originalId);
            seed.Parameters.AddWithValue("analytics", originalAnalytics.Id);
            await seed.ExecuteNonQueryAsync();
        }
        await using var worker = NpgsqlDataSource.Create(workerConnection);
        var correction = new ReplayRun(correctionRun, replay, 67, historicalDay.AddDays(1), historicalDay.AddDays(2),
            await PinnedDrop.PinAsync(dataDirectory, 67, archive, default), originalPin.Snapshot.Versions.Sources!,
            ConfigurationVersionReader.References(ConfigurationVersionReader.Select(68, [])),
            originalPin.Snapshot.BatchIds.ToArray(), originalAnalytics.Id, null, [], false);
        Require(ReplayRestatementRunner.AffectedFrom(history, late, historicalDay.AddDays(1)) is { } affected && affected <= historicalDay,
            "Actual late-arriving ticket drop affects the historical date");
        await new ReplayRestatementRunner(worker, batches, processor, analytics).RebuildAsync(correction, late.Id, default);
        var revisions = await gateway.ReadWorkflowDatesAsync(historicalDay, historicalDay, default);
        Require(revisions.Count == 2 && revisions[1].SnapshotId == originalId,
            "Real restatement runner supplies both authorized historical revision identities");

        // Publish the latest actual Worker evidence under the current approved
        // test configuration. Do not project the earlier certification-only
        // baseline snapshot, which would create an ambiguous latest cutoff.
        var latest = await processor.PrepareAsync(dataDirectory, 91, lastDay,
            ConfigurationVersionReader.References(ConfigurationVersionReader.Select(91, [approved, metricApproved, nativeApproved])));
        var latestRuns = await processor.CalculateAsync(latest.Projection);
        var latestAnalytics = await analytics.BuildAsync(latest.Projection, latestRuns, null, [], default);
        // Controlled publication in the isolated acceptance fixture, with the
        // real formal schema, authorized Worker numbers and publication service.
        // This is not a production report or a fabricated model response.
        const string latestRun = "workflow-browser-acceptance-latest";
        await using (var seed = fixture.CreateCommand("""
            INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
            VALUES(@run,@replay,90,jsonb_build_object('Cutoff',@cutoff::date),
                clock_timestamp()+interval '10 minutes','succeeded','fixture');
            INSERT INTO run_control.jobs(run_id,stage,sequence,state,result)
            VALUES(@run,'report-evidence',3,'succeeded',@analytics);
            """))
        {
            seed.Parameters.AddWithValue("run", latestRun);
            seed.Parameters.AddWithValue("replay", replay);
            seed.Parameters.AddWithValue("cutoff", lastDay);
            seed.Parameters.AddWithValue("analytics", latestAnalytics.Id);
            await seed.ExecuteNonQueryAsync();
        }
        var scheduled = (await new PostgreSqlScheduledReportStore(api).ReadReportsAsync(latestRun, default))
            .Single(r => r.ActorId == senior.Id);
        var reportEvidence = new ReportEvidenceService(new ManagerIdentityResolver([]), new AccessPolicy(),
            gateway, new AuditService(new PostgreSqlAuditStore(api)));
        var proven = (await reportEvidence.ReadForActorAsync(new(senior.Id), scheduled.Snapshot,
            scheduled.ScopeId, scheduled.Id, null, default)).Evidence
            ?? throw new InvalidDataException("Browser report evidence unavailable.");
        var selectedNumber = proven.Numbers.FirstOrDefault(n => n.Measure == "K_ORG_ORDERS" && n.Period == lastDay)
            ?? throw new InvalidDataException("Browser report lacks the independently checked order count.");
        var payload = JsonSerializer.Serialize(new
        {
            report_day = scheduled.ReportDay, manager_id = scheduled.ActorId,
            items = Array.Empty<object>(),
            numbers = new[] { new
            {
                kpi_id = selectedNumber.Measure, entity_id = selectedNumber.ScopeId,
                dim = selectedNumber.DimensionValue ?? "", kpi_date = selectedNumber.Period,
                value = selectedNumber.Value, query_id = selectedNumber.SourceQueryId
            } },
            data_issues = Array.Empty<object>(), text_fa = "گزارش آزمون یکپارچه بر پایه دادهٔ معتبر"
        });
        var published = await new ReportPublisher(new PostgreSqlReportPublicationStore(api),
            new SubmissionSchemas(dataDirectory), reportEvidence).PublishAsync(latestRun, scheduled, payload,
                ActivityTraceId.CreateRandom().ToHexString(), [selectedNumber], default);
        Require(published.VersionRef == "report-version/" + scheduled.Id,
            "Browser fixture publishes an immutable authorized report through the actual publisher");
        Require((await gateway.ReadLatestProjectionAsync(default))?.Snapshot.Id == latest.Projection.Snapshot.Id,
            "Unique latest real Workflow snapshot matches the approved test organization");
        Require(priorHash == await ScopedHashAsync(originalId), "Latest and restated processing leave the original legacy manifest unchanged");

        async Task<string> ScopedHashAsync(string id)
        {
            await using var command = fixture.CreateCommand("SELECT content_hash FROM scoped_evidence.projections WHERE snapshot_id=@id");
            command.Parameters.AddWithValue("id", id);
            return await command.ExecuteScalarAsync() as string ?? throw new InvalidDataException("Missing scoped hash.");
        }
    }

    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidDataException(label);
        Console.WriteLine("PASS " + label);
    }
}
