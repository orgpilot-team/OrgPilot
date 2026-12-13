using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.RunOrchestration;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.ChartPresentation.Validation;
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
        PreparedKpiDay? workflowReference = null;
        if (pending.Count > 0)
        {
            Console.WriteLine($"Certifying {pending.Count} initially unpopulated KPI definitions on the reference cutoff");
            var reference = await processor.PrepareAsync(dataDirectory, 91, new DateOnly(2026, 10, 20),
                ConfigurationVersionReader.References(ConfigurationVersionReader.Select(91, [])));
            await CertifyAsync(reference.Projection, pending, allowEmpty: false);
            workflowReference = reference;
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
        var disabledSnapshot = SnapshotBuilder.Build(3, thresholdPrepared.Projection.Snapshot.Cutoff, disabledPins, history);
        Require(disabledSnapshot.Versions.KpiVersions!.All(v => v.KpiId != nativeRef.KpiId),
            "Canonical snapshot construction accepts disabled additional KPI tombstones");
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
        var publisher = new ReportPublisher(new PostgreSqlReportPublicationStore(api), schemas, evidence);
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

        // Exercise real canonical input after the historical publication checks so
        // the separate native projection cannot change their latest-snapshot selection.
        var originalProjection = await gateway.ReadProjectionAsync(originalSnapshot.Id, default)
            ?? throw new InvalidDataException("Original scoped projection missing.");
        var senior = originalProjection.Organization.Managers.Single(m => m.ScopeId == "ORG");
        var workflowRequest = new EvidenceRequest(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, "ORG");
        var workflowPolicy = new AccessPolicy();
        var workflowGrant = workflowPolicy.Authorize(new(senior.Id), originalProjection, workflowRequest)
            ?? throw new InvalidDataException("Original senior workflow grant missing.");
        var ordinaryScopes = workflowPolicy.DescribeDashboardAccess(new(senior.Id), originalProjection)!.VisibleScopes
            .Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var workflowScopes = workflowPolicy.DescribeWorkflowAggregateScopes(new(senior.Id), originalProjection, "ORG");
        Require(originalProjection.Organization.Teams.Any(team => !ordinaryScopes.Contains(team.Id) &&
            workflowScopes.Contains(team.Id) && workflowPolicy.Authorize(new(senior.Id), originalProjection,
                new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, team.Id)) is null),
            "Workflow aggregate scope includes team-owned stages without expanding ordinary metric permission");
        Require(originalProjection.Organization.Managers.Where(m => m.ScopeId != "ORG").All(m =>
            workflowPolicy.DescribeWorkflowAggregateScopes(new(m.Id), originalProjection, "ORG").Count == 0),
            "Workflow aggregate scope cannot be acquired by subordinate managers");
        var originalControl = (await gateway.ReadWorkflowControlAsync(workflowGrant, false, default)).Single();
        Require(originalControl.GetProperty("snapshot").GetProperty("id").GetString() == originalSnapshot.Id &&
            originalControl.GetProperty("workflows").EnumerateArray().Sum(w => w.GetProperty("stages").GetArrayLength()) == 12 &&
            originalControl.GetProperty("workflows").EnumerateArray().SelectMany(w => w.GetProperty("stages").EnumerateArray())
                .All(stage => stage.GetProperty("recordSelections").GetArrayLength() == 0),
            "Actual Worker Control Room projection is pinned and aggregate-only across all 12 stages");
        Require(originalControl.GetProperty("workflows").EnumerateArray().All(w =>
                w.GetProperty("signals").GetProperty("availability").GetString() == "available" &&
                w.GetProperty("signals").GetProperty("value").ValueKind == JsonValueKind.Array &&
                w.GetProperty("stages").EnumerateArray().All(s =>
                    s.GetProperty("signals").GetProperty("availability").GetString() == "partial")),
            "Only authorized registered KPI signal references are supplied; legacy stage context stays partial");
        var correctedProjection = await gateway.ReadProjectionAsync(expectedCorrection.Snapshot.Id, default)
            ?? throw new InvalidDataException("Restated scoped projection missing.");
        var correctedGrant = workflowPolicy.Authorize(new(senior.Id), correctedProjection, workflowRequest)
            ?? throw new InvalidDataException("Restated senior workflow grant missing.");
        var correctedControl = (await gateway.ReadWorkflowControlAsync(correctedGrant, false, default)).Single();
        Require(correctedControl.GetProperty("snapshot").GetProperty("revision").GetString() == "restated" &&
            correctedControl.GetProperty("snapshot").GetProperty("observationDate").GetString() ==
                originalControl.GetProperty("snapshot").GetProperty("observationDate").GetString() &&
            correctedControl.GetProperty("snapshot").GetProperty("id").GetString() != originalSnapshot.Id,
            "Original and corrected Control Room observations retain distinct immutable identities");
        var revisions = await gateway.ReadWorkflowDatesAsync(cutoff, cutoff, default);
        Require(revisions.Count == 2 && revisions[0].SnapshotId == expectedCorrection.Snapshot.Id &&
            revisions[1].SnapshotId == originalSnapshot.Id,
            "Workflow revision discovery returns the latest correction followed by the original on the same business day");
        var productDashboard = new ProductDashboardService(workflowPolicy, gateway, evidence,
            new ScopedEvidenceService(new ManagerIdentityResolver([]), workflowPolicy, gateway,
                new AuditService(new PostgreSqlAuditStore(api))), archive, new ChartPolicy());
        var seniorActor = new DecisionActor(senior.Id, "ORG", correctedProjection.Organization,
            correctedProjection.Snapshot.OrganizationVersion, 2, cutoff.AddDays(1), DateTimeOffset.UtcNow);
        var originalRoom = await productDashboard.ReadWorkflowsAsync(seniorActor, originalProjection,
            "ORG", default, correctedProjection.Snapshot.Id);
        var correctedRoom = await productDashboard.ReadWorkflowsAsync(seniorActor, correctedProjection,
            "ORG", default, correctedProjection.Snapshot.Id);
        Require(originalRoom?.ControlRoom is { } originalPayload && correctedRoom?.ControlRoom is { } correctedPayload &&
            originalPayload.GetProperty("selection").GetProperty("snapshot").GetProperty("id").GetString() == originalSnapshot.Id &&
            correctedPayload.GetProperty("selection").GetProperty("snapshot").GetProperty("id").GetString() == expectedCorrection.Snapshot.Id &&
            originalPayload.GetProperty("availableSnapshots").EnumerateArray().Any(pin =>
                pin.GetProperty("id").GetString() == expectedCorrection.Snapshot.Id) &&
            correctedPayload.GetProperty("availableSnapshots").EnumerateArray().Any(pin =>
                pin.GetProperty("id").GetString() == originalSnapshot.Id),
            "Product workflow API serves either authorized revision with the same independently validated date list");
        if (OpenApiWireChecks.Enabled)
            Require(OpenApiWireChecks.Matches("WorkflowStateResponse", originalRoom),
                "Actual aggregate Control Room API response conforms to the web contract");
        Require(originalProjection.Organization.Managers.Where(m => m.ScopeId != "ORG").All(m =>
                workflowPolicy.Authorize(new(m.Id), originalProjection, workflowRequest) is null),
            "Non-senior managers cannot receive the aggregate workflow grant");
        await using (var connection = await api.OpenConnectionAsync())
        await using (var tx = await connection.BeginTransactionAsync())
        {
            await using (var role = new NpgsqlCommand("SET LOCAL ROLE orgpilot_scoped_evidence_reader", connection, tx))
                await role.ExecuteNonQueryAsync();
            await using var denied = new NpgsqlCommand("SELECT count(*) FROM scoped_evidence.workflow_control", connection, tx);
            Require(Convert.ToInt64(await denied.ExecuteScalarAsync()) == 0,
                "Workflow Control Room database view refuses reads without a transaction-bound grant");
            await using var deniedSignals = new NpgsqlCommand(
                "SELECT scoped_evidence.read_workflow_signals(@snapshot,'ORG',@manager)", connection, tx);
            deniedSignals.Parameters.AddWithValue("snapshot", originalSnapshot.Id);
            deniedSignals.Parameters.AddWithValue("manager", senior.Id);
            Require(await deniedSignals.ExecuteScalarAsync() is null or DBNull,
                "Workflow signal context refuses unbound recipient reads");
            await tx.RollbackAsync();
        }
        var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, "ORG");
        var grant = new AccessPolicy().Authorize(new(senior.Id), originalProjection, request)
            ?? throw new InvalidDataException("Original senior metric grant missing.");
        const string orderSql = "SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM orders GROUP BY CAST(created_at AS date)";
        var actualPreview = await gateway.ReadNativePreviewAsync(grant, orderSql, cutoff, cutoff, default);
        Require(actualPreview.Count == 1 && decimal.Parse(actualPreview[0].Value!, System.Globalization.CultureInfo.InvariantCulture) == originalOrders,
            "Live native SQL preview matches actual original Worker order count");
        await using (var noGrant = api.CreateCommand("SELECT count(*) FROM kpi.preview_native_daily(@snapshot,'ORG',@sql,@date,@date)"))
        {
            noGrant.Parameters.AddWithValue("snapshot", originalSnapshot.Id);
            noGrant.Parameters.AddWithValue("sql", orderSql);
            noGrant.Parameters.AddWithValue("date", cutoff);
            Require(Convert.ToInt64(await noGrant.ExecuteScalarAsync()) == 0,
                "Native preview database function refuses unbound reads");
        }
        Require((await gateway.ReadNativeCatalogAsync(grant, null, 6, default)).Count == 0,
            "Historical baseline snapshot cannot discover an unpinned additional definition");
        await scope.ServiceProvider.GetRequiredService<IScopedEvidenceProjectionStore>().SaveAsync(
            thresholdPrepared.Projection, new Dictionary<string, KpiDefinition>{{nativeDefinition.KpiId, nativeDefinition}},
            [nativeRun], [], originalProjection.Organization, default);
        var nativeProjection = await gateway.ReadProjectionAsync(thresholdPrepared.Projection.Snapshot.Id, default)
            ?? throw new InvalidDataException("Native scoped projection missing.");
        var nativeSenior = nativeProjection.Organization.Managers.Single(m => m.ScopeId == "ORG");
        var nativeGrant = new AccessPolicy().Authorize(new(nativeSenior.Id), nativeProjection, request)
            ?? throw new InvalidDataException("Native senior metric grant missing.");
        var nativeCatalog = await gateway.ReadNativeCatalogAsync(nativeGrant, null, 6, default);
        Require(nativeCatalog.Single().DefinitionId == nativeRef.DefinitionId,
            "Native catalog discovers the exact pinned additional KPI without a hardcoded identifier list");
        await using (var configurationDb = new ConfigurationDbContext(configurationOptions.Options))
        {
            var dashboard = new ProductAdditionalKpiService(new AccessPolicy(), gateway, evidence, new SharedVisualizationReader(configurationDb),
                new OrgPilot.ChartPresentation.Validation.ChartPolicy(), new AuditService(new PostgreSqlAuditStore(api)));
            var actor = new OrgPilot.BackendApi.Modules.ManagerInteraction.DecisionActor(nativeSenior.Id, "ORG", nativeProjection.Organization,
                nativeProjection.Snapshot.OrganizationVersion, 3, thresholdPrepared.Projection.Snapshot.Cutoff, DateTimeOffset.UnixEpoch);
            var page = await dashboard.ReadAsync(actor, nativeProjection, "ORG", cutoff, cutoff.AddDays(1), null, 5, false, default)
                ?? throw new InvalidDataException("Native dashboard delivery missing.");
            var item = page.Items.Single();
            var expectedPoints = nativeRun.Points.Where(n => n.Date >= cutoff && n.Date <= cutoff.AddDays(1) && n.Status == "available" && n.Value.HasValue).ToArray();
            Require(expectedPoints.Length>0 && item.Points.Length == expectedPoints.Length &&
                item.Definition.DefinitionId == nativeRef.DefinitionId && item.Visualization.ChartType == "line" &&
                item.Points.All(p => expectedPoints.Any(n => n.Date == p.Period &&
                    n.Value!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) == p.Value)),
                "Additional KPI dashboard only returns verified pinned Worker values");
            Require(await dashboard.ReadAsync(actor, nativeProjection, "unauthorized-scope", cutoff, cutoff.AddDays(1), null, 5, false, default) is null,
                "Additional KPI dashboard refuses unauthorized scope");
        }

        var discovery = await OrgPilot.BackendApi.Modules.ManagerInteraction.NativeQuestionCatalog.ReadAsync(gateway, nativeGrant, default);
        Require(discovery.Items.Single().Measure == nativeRef.KpiId && !discovery.Truncated &&
            (await OrgPilot.BackendApi.Modules.ManagerInteraction.NativeQuestionCatalog.ReadAsync(gateway, grant, default)).Items.Length == 0,
            "Assistant discovers only native metadata pinned in the authorized snapshot");
        var audit = new AuditService(new PostgreSqlAuditStore(api));
        var registeredReads = new ScopedEvidenceService(new ManagerIdentityResolver([]), new AccessPolicy(), gateway, audit);
        var nativeRequest = request with { Measure = nativeRef.KpiId };
        // The synthetic late-order drop deliberately contains no web_sessions.
        // History may still contain previous values, but current-day reads must not reuse them.
        var unavailable = await registeredReads.ReadForActorAsync(new(nativeSenior.Id), nativeProjection.Snapshot,
            nativeRequest, default);
        Require(unavailable.Outcome == "data_unavailable" && unavailable.Rows.Count == 0,
            "Assistant registered read refuses to substitute historical values for an absent current source");

        // Use the real, read-only day_002 drop for the positive current-day case.
        // Keep the synthetic restatement history independent of this complete input.
        var currentCutoff = cutoff.AddDays(1);
        var actualDrop = await processor.IngestAsync(dataDirectory, 2, currentCutoff);
        var complete = await processor.PrepareAsync(dataDirectory, 3, currentCutoff, thresholdVersions,
            [.. history.Take(2), actualDrop]);
        var currentRun = await kpiCalculator.CalculateAsync(complete.Projection, nativeRef.DefinitionId);
        await kpiCalculator.RecheckForReportAsync(complete.Projection, currentRun, default);
        var currentPoint = currentRun.Points.Single(p => p.Date == currentCutoff && p.Dimension is null);
        Require(currentPoint.Status == "available" && currentPoint.Value.HasValue,
            "The real current source produces a measured native KPI value");
        await scope.ServiceProvider.GetRequiredService<IScopedEvidenceProjectionStore>().SaveAsync(
            complete.Projection, new Dictionary<string, KpiDefinition> { { nativeDefinition.KpiId, nativeDefinition } },
            [currentRun], [], originalProjection.Organization, default);
        var completeProjection = await gateway.ReadProjectionAsync(complete.Projection.Snapshot.Id, default)
            ?? throw new InvalidDataException("Complete native scoped projection missing.");
        var completeSenior = completeProjection.Organization.Managers.Single(m => m.ScopeId == "ORG");

        bool MatchesCurrentPoint(JsonElement row) =>
            row.GetProperty("measure").GetString() == nativeRef.KpiId &&
            row.GetProperty("scope_id").GetString() == "ORG" &&
            row.GetProperty("period").GetString() == currentCutoff.ToString("yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture) &&
            row.GetProperty("source_query_id").GetString() == currentRun.QueryId &&
            row.GetProperty("value").GetDecimal() == currentPoint.Value;

        var answerRead = await registeredReads.ReadForActorAsync(new(completeSenior.Id), completeProjection.Snapshot,
            nativeRequest, default);
        Require(answerRead.Outcome == "available" && answerRead.Rows.Count == 1 &&
            answerRead.Rows.All(MatchesCurrentPoint),
            "Assistant registered read uses actual native Worker evidence, not model values");

        var adHoc = new AdHocEvidenceService(new ManagerIdentityResolver([]), new AccessPolicy(), gateway, audit);
        var sql = $"SELECT scope_id, period, measure, value, source_query_id FROM metrics WHERE measure = '{nativeRef.KpiId}'";
        var adHocRead = await adHoc.ReadForActorAsync(new(completeSenior.Id), completeProjection.Snapshot,
            request, "native-assistant-acceptance", sql, default);
        Require(adHocRead.Outcome == "available" && adHocRead.Rows.Count == 1 &&
            adHocRead.Rows.All(MatchesCurrentPoint),
            "Assistant validated ad-hoc SQL returns the same pinned native value and query lineage");

        // The test-only authority submits actual approved configuration in this
        // disposable database after all existing historical acceptance checks.
        // The product-only worker sees those approvals through its normal reader.
        await using (var productDb = new ConfigurationDbContext(configurationOptions.Options))
        {
            var productAuthority = new ProductProfileFixtureAuthority(nativeSenior.Id);
            var productService = new ConfigurationService(new ConfigurationStore(productDb), productAuthority,
                new ConfigurationValidator(new PostgreSqlKpiCatalog(apiConnection)));
            var prefix = "product-profile-acceptance:"+Guid.NewGuid().ToString("N");
            var org = await productService.SubmitAsync(CandidateKind.Organization, "ORG", 1, nativeSenior.Id, prefix+":org",
                new OrganizationRevision([new("ORG", null, nativeSenior.Id)], [], [new(nativeSenior.Id, "ORG")], []));
            await productService.ApproveAsync(org.Id, nativeSenior.Id, 1);
            var receipt = thresholdReceipt ?? throw new InvalidDataException("Certified fixture receipt missing.");
            var initialBase = await productService.SubmitAsync(CandidateKind.KpiDefinition, thresholdBase.KpiId, 1,
                nativeSenior.Id, prefix+":certified", new KpiChange(thresholdBase.KpiId, thresholdBase.Id, receipt.Id));
            await productService.ApproveAsync(initialBase.Id, nativeSenior.Id, 1);
            var baseProof = new OperationalThresholdProof(thresholdBase.Id, receipt.Id, thresholdBase.EntityId);
            var inactive = await productService.SubmitValidatedAsync(CandidateKind.KpiDefinition, thresholdBase.KpiId, 2,
                nativeSenior.Id, ProductKpiAvailabilityChange.Prefix+prefix,
                new ProductKpiAvailabilityChange(thresholdBase.KpiId, thresholdBase.Id, baseProof, true,
                    initialBase.Id, org.Id, EvidenceProjectionVersion.Current), default);
            await productService.ApproveAsync(inactive.Id, nativeSenior.Id, 2);
            var nativeDraft = new ManagedKpiDraft(nativeDefinition.KpiId, nativeDefinition.EntityId, nativeDefinition.Name,
                nativeDefinition.Unit, nativeDefinition.PostgreSql, nativeDefinition.Direction, nativeDefinition.Target,
                nativeDefinition.Warn, nativeDefinition.Crit, nativeDefinition.EscalateAfterDays, nativeDefinition.Precision ?? 0);
            var nativeCandidate = await productService.SubmitAsync(CandidateKind.KpiDefinition, nativeRef.KpiId, 2,
                nativeSenior.Id, ProductManagedKpiChange.Prefix+prefix,
                new ProductManagedKpiChange(nativeRef.KpiId, nativeRef.DefinitionId, nativeRef.ThresholdProof!,
                    nativeDraft, null, null, null, null, org.Id, EvidenceProjectionVersion.Current));
            await productService.ApproveAsync(nativeCandidate.Id, nativeSenior.Id, 2);

            var active = await new ActiveConfigurationReader(workerConnection).ReadAsync(3, default);
            Require(active.OrganizationRevisionId == org.Id && active.KpiVersions.Any(v => v.KpiId == thresholdBase.KpiId && v.Disabled),
                "Product worker reads actual approved organization and disabled registration");
            var minimal = Directory.CreateTempSubdirectory("orgpilot-registry-only-");
            try
            {
                foreach (var path in new[]{"calendar/calendar_days.csv", "config/monthly_targets.csv",
                    "config/reference_views.sql", "config/escalation_rules.csv", "config/workflow_definitions.csv"})
                {
                    var destination = Path.Combine(minimal.FullName, path);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(Path.Combine(dataDirectory, path), destination);
                }
                var productSources = await SnapshotInputReferences.PinProductAsync(minimal.FullName, archive, active, default);
                var prepared = await processor.PrepareProductAsync(productSources, 3, cutoff.AddDays(1), active, history);
                Require(prepared.Baseline.Count == 0 && prepared.Projection.Snapshot.Versions.ProductRegistryOnly &&
                    prepared.Projection.Snapshot.Versions.KpiVersions!.Single().DefinitionId == nativeRef.DefinitionId,
                    "Product preparation needs no evaluation KPI dictionary or organization files");
                var productRuns = await processor.CalculateAsync(prepared.Projection);
                Require(productRuns.Count == 1 && productRuns[0].Points.SequenceEqual(nativeRun.Points),
                    "Product worker calculates only enabled registry definitions without evaluation baseline");
                var productReport = await analytics.BuildAsync(prepared.Projection, productRuns, null, [], default);
                Require(productReport.Reports.Count == 1 && productReport.Workflows.Count == 0 &&
                    productReport.Reports.Single().Candidate.Numbers.All(n => n.KpiId == nativeRef.KpiId),
                    "Product report derives its audience and values from enabled registrations, without inventing absent workflow stages");
            }
            finally { minimal.Delete(true); }
        }

        // Test every acceptance pin against the independent final-screen reference.
        // All exports are aggregate-only and written to a disposable CI directory.
        if (Environment.GetEnvironmentVariable("WORKFLOW_CONTROL_ACCEPTANCE_OUTPUT") is { Length: > 0 } workflowOutput)
        {
            workflowReference ??= await processor.PrepareAsync(dataDirectory, 91, new DateOnly(2026, 10, 20),
                ConfigurationVersionReader.References(ConfigurationVersionReader.Select(91, [])));
            var directory = Path.GetDirectoryName(workflowOutput)!;
            var original66 = await processor.PrepareAsync(dataDirectory, 67, new DateOnly(2026, 9, 26),
                ConfigurationVersionReader.References(ConfigurationVersionReader.Select(67, [])));
            var history66 = await batches.ReadManyAsync(original66.Projection.Snapshot.BatchIds.ToArray());
            var late67 = await processor.IngestAsync(dataDirectory, 67, new DateOnly(2026, 9, 27));
            var restated66 = await processor.RestateAsync(original66.Projection.Snapshot.Id,
                history66.Append(late67).ToArray(), default);
            var original70 = await processor.PrepareAsync(dataDirectory, 71, new DateOnly(2026, 9, 30),
                ConfigurationVersionReader.References(ConfigurationVersionReader.Select(71, [])));
            var registry = scope.ServiceProvider.GetRequiredService<IKpiRegistry>();
            foreach (var (pin, name) in new[]
            {
                (workflowReference.Projection, "worker.json"),
                (original70.Projection, "day70.json"),
                (original66.Projection, "day66-original.json"),
                (restated66, "day66-restated.json")
            })
            {
                var pinned = await registry.ReadManyAsync(pin.Snapshot.Versions.KpiVersions!
                    .Select(version => version.DefinitionId).ToArray(), default);
                var definitions = pinned.ToDictionary(definition => definition.KpiId, StringComparer.Ordinal);
                var referenceRuns = await processor.CalculateAsync(pin);
                var workflowInputs = await scope.ServiceProvider.GetRequiredService<PinnedWorkflowInputsReader>()
                    .ReadAsync(pin.Snapshot, definitions, default);
                var cohorts = await WorkflowControlCohortReader.ReadAsync(workerConnection, pin, definitions, referenceRuns, default);
                var control = WorkflowControlProjection.Build(pin, definitions, referenceRuns,
                    workflowInputs.Stages, workflowInputs.Organization.Revision, default, cohorts)
                    ?? throw new InvalidDataException("Reference pin has no Control Room projection: " + name);
                await File.WriteAllTextAsync(Path.Combine(directory, name), control.GetRawText());
                Console.WriteLine("PASS real Worker Control Room projection exported: " + name);
            }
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

    private sealed class ProductProfileFixtureAuthority(string actor) : IConfigurationAuthority
    {
        public Task DemandAsync(string actorId, CandidateKind kind, string key, CancellationToken token) =>
            actorId == actor ? Task.CompletedTask : throw new UnauthorizedAccessException();
    }

}
