using System.Diagnostics;
using System.Text.Json;
using Npgsql;
using Microsoft.Extensions.Configuration;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;

namespace OrgPilot.Acceptance;

// Uses isolated synthetic historical snapshots and real scoped report reads,
// publication functions and filesystem export receipts. This exercises the
// publication boundary after the Worker has delivered a restatement receipt.
internal static class RestatementPublicationChecks
{
    internal static async Task RunAsync(NpgsqlDataSource api, NpgsqlDataSource fixture,
        EvidenceSnapshot snapshot, ReportEvidenceService evidence, string dataDirectory,
        Action<bool, string> check)
    {
        var replay = snapshot.Id + "-restatement";
        var originalRun = replay + "-original";
        var originalReport = snapshot.Id + "-report";
        var trace = ActivityTraceId.CreateRandom().ToHexString();
        var schemas = new SubmissionSchemas(dataDirectory);
        var store = new PostgreSqlScheduledReportStore(api);
        var publisher = new ReportPublisher(new PostgreSqlReportPublicationStore(api), schemas, evidence);
        var output = Directory.CreateTempSubdirectory("orgpilot-restatement-");
        try
        {
            await using (var seed = fixture.CreateCommand("""
                INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
                VALUES(@run,@replay,0,'{}',clock_timestamp()+interval '5 minutes','succeeded','fixture');
                INSERT INTO run_control.jobs(run_id,stage,sequence,state,result)
                VALUES(@run,'report-evidence',3,'succeeded',@snapshot);
                """))
            {
                seed.Parameters.AddWithValue("run", originalRun);
                seed.Parameters.AddWithValue("replay", replay);
                seed.Parameters.AddWithValue("snapshot", snapshot.Id);
                await seed.ExecuteNonQueryAsync();
            }

            var original = (await store.ReadReportsAsync(originalRun, default)).Single();
            var originalRead = await evidence.ReadForActorAsync(new("M1"), snapshot, "ORG", originalReport,
                null, default);
            var originalNumber = originalRead.Evidence!.Numbers.Single(n => n.SourceQueryId == "query-org");
            check(originalNumber.Value == 17m && original.Snapshot == snapshot,
                "Original historical report reads the pinned authorized observation");
            var originalPayload = Brief(originalNumber);
            var published = await publisher.PublishAsync(originalRun, original, originalPayload, trace,
                [originalNumber], default);
            var publishedCharts = await ReadPublishedChartsAsync(published.VersionRef);
            check(publishedCharts is not null, "Validated chart projection is atomically linked to the original report version.");
            var originalBundle = OrgPilot.ChartPresentation.Serialization.ChartSpecSerializer.DeserializeBundle(publishedCharts!);
            check(originalBundle.Charts.Length == 1 &&
                originalBundle.Charts[0].SourceVersion == published.VersionRef &&
                originalBundle.Charts[0].Series[0].Points.Select(point => point.Value).SequenceEqual(new decimal?[] { 13m, 17m }),
                "Published chart contains the independently verified original points and version.");
            var exporter = new SubmissionExporter(schemas, new SubmissionDirectory(output.FullName),
                new PostgreSqlSubmissionReceiptStore(api));
            var exported = await exporter.ExportBriefAsync("canonical-report/" + originalReport, 1, "M1",
                published.Payload, published.TraceId, [originalNumber], default);
            var path = Path.Combine(output.FullName, "briefs", "day_001", "M1.json");

            var first = await SeedCorrectionAsync(1, 23m);
            var firstRows = await store.ReadRestatementsAsync(first.Run, default);
            var firstRow = firstRows.Single();
            check(firstRow.PreviousRef == published.VersionRef && firstRow.OriginalRef == published.VersionRef &&
                firstRow.Report.Snapshot == first.Snapshot && !firstRow.Report.Exported &&
                await store.ExpectedRestatementsAsync(first.Run, default) == 2,
                "Restatement plan pins original lineage and detects missing manager coverage");
            var firstNumber = await ReadCorrectionAsync(first);
            check(firstNumber.Value == 23m &&
                await RejectAsync<InvalidDataException>(() => publisher.PublishAsync(first.Run, firstRow.Report,
                    Brief(originalNumber), trace, [firstNumber], default, firstRow.PreviousRef)),
                "Corrected publication rejects stale numeric evidence from the original snapshot");
            check(await RejectPostgresAsync("22023", () => publisher.PublishAsync(first.Run, firstRow.Report,
                    Brief(firstNumber), trace, [firstNumber], default, "wrong-predecessor")),
                "Corrected publication rejects an unrelated predecessor");
            var version1 = await publisher.PublishAsync(first.Run, firstRow.Report, Brief(firstNumber),
                trace, [firstNumber], default, firstRow.PreviousRef);
            check((await store.ReadRestatementsAsync(first.Run, default)).Single().Report.Exported &&
                version1.Hash != published.Hash,
                "Restatement persists a distinct validated version within the deadline");

            var second = await SeedCorrectionAsync(2, 25m);
            var secondRow = (await store.ReadRestatementsAsync(second.Run, default)).Single();
            check(secondRow.PreviousRef == version1.VersionRef && secondRow.OriginalRef == published.VersionRef,
                "A later correction follows the preceding restatement and retains the original reference");
            var secondNumber = await ReadCorrectionAsync(second);
            var version2 = await publisher.PublishAsync(second.Run, secondRow.Report, Brief(secondNumber),
                trace, [secondNumber], default, secondRow.PreviousRef);
            check(secondNumber.Value == 25m && version2.Hash != version1.Hash &&
                (await store.ReadRestatementsAsync(second.Run, default)).Single().Report.Exported,
                "The second corrected observation is independently published");

            var retry = (await store.ReadRestatementsAsync(first.Run, default)).Single();
            check(retry.PreviousRef == published.VersionRef &&
                await publisher.PublishAsync(first.Run, retry.Report, Brief(firstNumber), trace,
                    [firstNumber], default, retry.PreviousRef) == version1,
                "A retry of an earlier knowledge drop cannot use a future restatement as predecessor");
            check(await ReadPublishedChartsAsync(published.VersionRef) == publishedCharts &&
                await ReadPublishedChartsAsync(version1.VersionRef) is null &&
                await ReadPublishedChartsAsync(version2.VersionRef) is null,
                "Restatements without their own charts never reuse or change the original chart section.");
            check(await publisher.ReadAsync(originalRun, originalReport, default) == published &&
                await File.ReadAllTextAsync(path) == originalPayload &&
                await exporter.ExportBriefAsync("canonical-report/" + originalReport, 1, "M1",
                    published.Payload, published.TraceId, [originalNumber], default) == exported,
                "Both corrections preserve the original publication, formal bytes and export receipt");
            check(await RejectAsync<InvalidOperationException>(() => exporter.ExportBriefAsync(
                    version2.VersionRef, 1, "M1", version2.Payload, version2.TraceId, [secondNumber], default)),
                "A restated version cannot overwrite the original formal submission");

            var gateway = new PostgreSqlScopedQuery(api);
            check((await gateway.ReadProjectionAtCutoffAsync(new DateOnly(2026, 11, 30), default))?.Snapshot.Id == second.Snapshot.Id,
                "Historical dashboard resolves the newest successful correction in the complete restatement chain.");
            check(await gateway.ReadProjectionAtCutoffAsync(new DateOnly(1900, 1, 1), default) is null,
                "An unavailable historical cutoff never falls back to another date.");
            var currentProjection = await gateway.ReadProjectionAsync(snapshot.Id, default)
                ?? throw new InvalidDataException("The current fixture projection is missing.");
            var now = DateTimeOffset.UtcNow;
            var actor = new DecisionActor("M1", "ORG", currentProjection.Organization, snapshot.OrganizationVersion,
                1, new DateOnly(2026, 11, 30), now);
            var otherActor = actor with { Id = "M2", ScopeId = "T1" };
            var dateRows = await gateway.ReadDashboardDatesAsync(new DateOnly(2026, 11, 30),
                new DateOnly(2026, 11, 30), default);
            check(dateRows.Count == 1 && dateRows[0].SnapshotId == second.Snapshot.Id &&
                dateRows[0].CorrectionReason == "synthetic-late-arrival",
                "Dashboard date discovery exposes the unique newest corrected version and its reason.");
            var reports = new ReportPresentationService(gateway, evidence, new AccessPolicy(), schemas,
                new ChartPolicy(), new ConfigurationBuilder().Build());
            var page = await reports.ReadVersionsAsync(actor, currentProjection, 2, null, default);
            var next = await reports.ReadVersionsAsync(actor, currentProjection, 2, page!.NextBeforeVersionRef, default);
            if (OpenApiWireChecks.Enabled)
            {
                check(OpenApiWireChecks.Matches("ReportVersionPage", page) &&
                    OpenApiWireChecks.Matches("ReportVersionPage", next),
                    "Actual serialized original/restated version pages conform to web-v1.");
            }
            check(page.Items.Count == 2 && page.NextBeforeVersionRef is not null && next is { Items.Count: 1 } &&
                page.Items.Concat(next.Items).Select(item => item.VersionRef).ToHashSet(StringComparer.Ordinal)
                    .SetEquals([published.VersionRef, version1.VersionRef, version2.VersionRef]),
                "Authorized report pagination preserves every immutable original and restated version.");
            var originalView = await reports.ReadVersionAsync(actor, currentProjection, published.VersionRef, default);
            var correctionView = await reports.ReadVersionAsync(actor, currentProjection, version1.VersionRef, default);
            if (OpenApiWireChecks.Enabled)
            {
                check(OpenApiWireChecks.Matches("ReportVersionView", originalView) &&
                    OpenApiWireChecks.Matches("ReportVersionView", correctionView),
                    "Actual serialized immutable report and restatement presentations conform to web-v1.");
            }
            check(originalView is { Presentation.Charts.Length: 1 } &&
                originalView.Presentation.ContentVersion == published.VersionRef &&
                originalView.Presentation.Charts[0].Series[0].Points.Select(p => p.Value).SequenceEqual(new decimal?[] { 13m, 17m }) &&
                correctionView is { Presentation.Charts.Length: 0, Presentation.UnavailableCharts.Length: 1 } &&
                correctionView.Version.OriginalRef == published.VersionRef &&
                correctionView.Presentation.Content.GetProperty("numbers")[0].GetProperty("value").GetDecimal() == 23m,
                "Product reads preserve the exact original chart and a distinct corrected report without chart backfill.");
            check(await reports.ReadVersionAsync(otherActor, currentProjection, published.VersionRef, default) is null &&
                await reports.ReadVersionAsync(actor with { OrganizationVersion = "stale" },
                    currentProjection, published.VersionRef, default) is null &&
                (await reports.ReadVersionsAsync(otherActor, currentProjection, 10, null, default))?.Items.Count == 0,
                "Product report reads cannot cross the recipient, scope or current organization version.");
            await using (var unbound = api.CreateCommand("""
                SELECT (SELECT count(*) FROM report_analysis.read_product_report_versions(NULL,NULL,10))=0
                    AND (SELECT count(*) FROM report_analysis.read_scoped_published_version(@version))=0
                """))
            {
                unbound.Parameters.AddWithValue("version", published.VersionRef);
                check(await unbound.ExecuteScalarAsync() is true,
                    "Published report metadata and bytes require a transaction-bound report grant.");
            }

            var expired = await SeedCorrectionAsync(3, 27m);
            var expiredRow = (await store.ReadRestatementsAsync(expired.Run, default)).Single();
            var expiredNumber = await ReadCorrectionAsync(expired);
            await using (var expire = fixture.CreateCommand("""
                UPDATE run_control.runs SET due_at=clock_timestamp()-interval '1 second' WHERE id=@run
                """))
            {
                expire.Parameters.AddWithValue("run", expired.Run);
                await expire.ExecuteNonQueryAsync();
            }
            check(await RejectPostgresAsync("55000", () => publisher.PublishAsync(expired.Run,
                    expiredRow.Report, Brief(expiredNumber), trace, [expiredNumber], default, expiredRow.PreviousRef)) &&
                !(await store.ReadRestatementsAsync(expired.Run, default)).Single().Report.Exported,
                "An expired unpublished correction cannot satisfy restatement coverage");

            async Task<string?> ReadPublishedChartsAsync(string version)
            {
                await using var command = fixture.CreateCommand("""
                    SELECT chart_bundle_json FROM report_analysis.published_versions
                    WHERE version_ref=@version AND (chart_bundle_json IS NULL OR
                        encode(sha256(convert_to(chart_bundle_json,'UTF8')),'hex')=chart_bundle_hash)
                    """);
                command.Parameters.AddWithValue("version", version);
                return await command.ExecuteScalarAsync() as string;
            }

            async Task<ReportEvidenceNumber> ReadCorrectionAsync(Correction correction)
            {
                var result = await evidence.ReadForActorAsync(new("M1"), correction.Snapshot, "ORG",
                    correction.ReportId, null, default);
                return result.Evidence!.Numbers.Single();
            }

            async Task<Correction> SeedCorrectionAsync(int day, decimal value)
            {
                var id = replay + "-snapshot-" + day;
                var run = replay + "-run-" + day;
                var report = id + "-report";
                var evidenceId = id + "-evidence";
                var query = id + "-query";
                await using var command = fixture.CreateCommand("""
                    INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
                    VALUES(@run,@replay,@day,'{}',clock_timestamp()+interval '5 minutes','succeeded','fixture');
                    INSERT INTO snapshots.snapshots ("Id","ReportDay","Payload","TraceId")
                    SELECT @snapshot,"ReportDay","Payload","TraceId" FROM snapshots.snapshots WHERE "Id"=@original_snapshot;
                    INSERT INTO scoped_evidence.projections
                        (snapshot_id,policy_version,organization_version,cutoff,organization,content_hash)
                    SELECT @snapshot,policy_version,organization_version,cutoff,organization,@snapshot
                    FROM scoped_evidence.projections WHERE snapshot_id=@original_snapshot;
                    INSERT INTO kpi.query_runs
                        ("Id","SnapshotId","DefinitionId","TraceId","KpiId","Unit","Precision","ProjectionHash","Sql","ResultHash")
                    SELECT @query,@snapshot,"DefinitionId","TraceId","KpiId","Unit","Precision","ProjectionHash","Sql",@snapshot
                    FROM kpi.query_runs WHERE "Id"='query-org';
                    INSERT INTO kpi.query_points ("QueryId","Ordinal","Date","Dimension","Value","Status")
                    VALUES(@query,0,DATE '2026-11-30',NULL,@value,'available');
                    INSERT INTO scoped_evidence.metric_points
                        (snapshot_id,resource,scope_id,period,measure,value,source_query_id)
                    VALUES(@snapshot,'metrics','ORG',DATE '2026-11-30','KPI',@value,@query);
                    INSERT INTO report_evidence.daily_results
                        ("Id","SnapshotId","PolicyVersion","ReportDay","Cutoff","ContentHash","TraceId")
                    SELECT @snapshot,@snapshot,"PolicyVersion","ReportDay","Cutoff",@snapshot,"TraceId"
                    FROM report_evidence.daily_results WHERE "Id"=@original_snapshot;
                    INSERT INTO report_evidence.internal_reports
                        ("ResultId","ManagerId","ScopeId","OrganizationVersion","ReportId","EvidenceId","Candidate","Evidence","TraceId")
                    SELECT @snapshot,"ManagerId","ScopeId","OrganizationVersion",@report,@evidence,
                        "Candidate" || jsonb_build_object('Id',@report,'EvidenceId',@evidence,'Numbers',
                            jsonb_build_array(jsonb_build_object('KpiId','KPI','QueryId',@query,'Value',@value,
                                'Status','available','Dimension',NULL))),
                        "Evidence" || jsonb_build_object('Id',@evidence,'SnapshotId',@snapshot,
                            'QueryIds',jsonb_build_array(@query),'WorkflowObservationIds','[]'::jsonb),
                        "TraceId"
                    FROM report_evidence.internal_reports WHERE "ReportId"=@original_report;
                    INSERT INTO run_control.restatement_results
                        (run_id,original_run_id,result_id,original_snapshot_id,reason)
                    VALUES(@run,@original_run,@snapshot,@original_snapshot,'synthetic-late-arrival');
                    """);
                command.Parameters.AddWithValue("run", run);
                command.Parameters.AddWithValue("replay", replay);
                command.Parameters.AddWithValue("day", day);
                command.Parameters.AddWithValue("snapshot", id);
                command.Parameters.AddWithValue("original_snapshot", snapshot.Id);
                command.Parameters.AddWithValue("original_run", originalRun);
                command.Parameters.AddWithValue("original_report", originalReport);
                command.Parameters.AddWithValue("report", report);
                command.Parameters.AddWithValue("evidence", evidenceId);
                command.Parameters.AddWithValue("query", query);
                command.Parameters.AddWithValue("value", value);
                await command.ExecuteNonQueryAsync();
                return new(run, snapshot with { Id = id }, report);
            }
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }

    private sealed record Correction(string Run, EvidenceSnapshot Snapshot, string ReportId);

    private static string Brief(ReportEvidenceNumber number) => JsonSerializer.Serialize(new
    {
        report_day = 1, manager_id = "M1", items = Array.Empty<object>(),
        numbers = new[] { new
        {
            kpi_id = number.Measure, entity_id = number.ScopeId, dim = number.DimensionValue ?? "",
            kpi_date = number.Period, value = number.Value, query_id = number.SourceQueryId
        } },
        data_issues = Array.Empty<object>(), text_fa = "گزارش آزمایشی بر پایه داده معتبر"
    });

    private static async Task<bool> RejectPostgresAsync(string sqlState, Func<Task> action)
    {
        try
        {
            await action();
            return false;
        }
        catch (PostgresException exception) when (exception.SqlState == sqlState)
        {
            return true;
        }
    }

    private static async Task<bool> RejectAsync<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
            return false;
        }
        catch (T)
        {
            return true;
        }
    }
}
