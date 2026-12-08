using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackendApi.Modules.RunControl;
using OrgPilot.BackgroundWorker.Modules.DecisionEffects;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.Acceptance;

// Explicit synthetic human approval and execution receipts; real Backend,
// scoped report reads, PostgreSQL history, and Worker effect evaluation.
// No claim that a production manager made or executed this decision.
internal static class ReplayDecisionIntegrationChecks
{
    internal static async Task RunAsync(string apiConnection, string workerConnection, NpgsqlDataSource api,
        NpgsqlDataSource fixture, EvidenceSnapshot original, ReportEvidenceService evidence,
        IProtectedFileArchive archive, ArchiveReference reference, OrganizationRevision organization,
        Action<bool, string> check)
    {
        using var activity = new Activity("acceptance.replay-decision").Start();
        var replay = original.Id + "-decision";
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(options, apiConnection);
        await using var db = new ConfigurationDbContext(options.Options);
        var versions = new ConfigurationVersionReader(db);
        var store = new ConfigurationStore(db);
        var candidate = new ConfigurationCandidate("", CandidateKind.Organization, "ORG", 1, 2, "M1",
            "replay:" + replay + ":synthetic-org", JsonSerializer.Serialize(organization));
        candidate = candidate with { Id = ConfigurationFingerprint.Of(candidate) };
        await store.SaveCandidateAsync(candidate, default);
        await store.SaveApprovalAsync(new(candidate.Id, "M1", 1, "synthetic-decision-fixture"), default);
        var configurationVersion = (await versions.ResolveAsync(4, replay, default)).Version;

        var priorSnapshot = replay + "-prior";
        var priorReport = priorSnapshot + "-report";
        var priorEvidence = priorSnapshot + "-evidence";
        var priorQuery = priorSnapshot + "-query";
        var priorRun = replay + "-drop-3";
        // Clone only the existing authorized synthetic KPI observation (17),
        // with distinct identities and the replay-specific organization version.
        await using (var seed = fixture.CreateCommand("""
            INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
            VALUES(@run,@replay,3,'{}',clock_timestamp()+interval '5 minutes','succeeded','fixture');
            INSERT INTO run_control.jobs(run_id,stage,sequence,state,result)
            VALUES(@run,'report-evidence',3,'succeeded',@snapshot);
            INSERT INTO snapshots.snapshots ("Id","ReportDay","Payload","TraceId")
            SELECT @snapshot,4,jsonb_set("Payload",'{Versions,Organization}',to_jsonb(@org::text)), "TraceId"
            FROM snapshots.snapshots WHERE "Id"=@original;
            INSERT INTO scoped_evidence.projections
                (snapshot_id,policy_version,organization_version,cutoff,organization,content_hash)
            SELECT @snapshot,policy_version,@org,cutoff,organization,@snapshot
            FROM scoped_evidence.projections WHERE snapshot_id=@original;
            INSERT INTO kpi.query_runs
                ("Id","SnapshotId","DefinitionId","TraceId","KpiId","Unit","Precision","ProjectionHash","Sql","ResultHash")
            SELECT @query,@snapshot,"DefinitionId","TraceId","KpiId","Unit","Precision","ProjectionHash","Sql","ResultHash"
            FROM kpi.query_runs WHERE "Id"='query-org';
            INSERT INTO kpi.query_points ("QueryId","Ordinal","Date","Dimension","Value","Status")
            SELECT @query,"Ordinal","Date","Dimension","Value","Status"
            FROM kpi.query_points WHERE "QueryId"='query-org';
            INSERT INTO scoped_evidence.metric_points
                (snapshot_id,resource,scope_id,period,measure,value,source_query_id)
            SELECT @snapshot,resource,scope_id,period,measure,value,@query
            FROM scoped_evidence.metric_points WHERE snapshot_id=@original AND source_query_id='query-org';
            INSERT INTO report_evidence.daily_results
                ("Id","SnapshotId","PolicyVersion","ReportDay","Cutoff","ContentHash","TraceId")
            SELECT @snapshot,@snapshot,"PolicyVersion",4,"Cutoff",@snapshot,"TraceId"
            FROM report_evidence.daily_results WHERE "Id"=@original;
            INSERT INTO report_evidence.internal_reports
                ("ResultId","ManagerId","ScopeId","OrganizationVersion","ReportId","EvidenceId","Candidate","Evidence","TraceId")
            SELECT @snapshot,"ManagerId","ScopeId",@org,@report,@evidence,
                jsonb_set("Candidate",'{Scope,OrganizationVersion}',to_jsonb(@org::text))
                    || jsonb_build_object('Id',@report,'EvidenceId',@evidence,'Items','[]'::jsonb,'Numbers',
                        jsonb_build_array(("Candidate"#>'{Numbers,0}') || jsonb_build_object('QueryId',@query))),
                jsonb_set(jsonb_set(jsonb_set("Evidence",'{Scope,OrganizationVersion}',to_jsonb(@org::text)),
                    '{Versions,Organization}',to_jsonb(@org::text)), '{Versions,Configuration}',to_jsonb(@config::text))
                    || jsonb_build_object('Id',@evidence,'SnapshotId',@snapshot,'QueryIds',jsonb_build_array(@query),
                        'Signals','[]'::jsonb,'WorkflowObservationIds','[]'::jsonb),
                "TraceId"
            FROM report_evidence.internal_reports WHERE "ReportId"=@original || '-report';
            """))
        {
            seed.Parameters.AddWithValue("run", priorRun);
            seed.Parameters.AddWithValue("replay", replay);
            seed.Parameters.AddWithValue("snapshot", priorSnapshot);
            seed.Parameters.AddWithValue("original", original.Id);
            seed.Parameters.AddWithValue("org", candidate.Id);
            seed.Parameters.AddWithValue("config", configurationVersion);
            seed.Parameters.AddWithValue("query", priorQuery);
            seed.Parameters.AddWithValue("report", priorReport);
            seed.Parameters.AddWithValue("evidence", priorEvidence);
            await seed.ExecuteNonQueryAsync();
        }

        var first = new DateOnly(2026, 11, 28);
        var calendar = new ReplayCalendar(replay, first, 7);
        var approvedAt = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        var executedAt = approvedAt.AddDays(1).AddHours(1);
        var prepare = Guid.NewGuid();
        var execute = Guid.NewGuid();
        var executionCommand = Guid.NewGuid();
        var decision = new ReplayDecisionGrant("synthetic-DE", ["ORG"], "M1", Guid.NewGuid(), approvedAt,
            calendar.CutoffFor(7), new("KPI", "ORG", 20m, "AtLeast", "@pinned"), 3,
            new("KPI", "ORG", 15m, "AtLeast", "@pinned"), null,
            [new(prepare, "آماده‌سازی آزمایشی", "ORG", "M1", executedAt, null, false),
             new(execute, "اجرای آزمایشی", "ORG", "M1", executedAt.AddHours(1), prepare, true)],
            [new(prepare, Guid.NewGuid(), "M1", "Executed", executedAt.AddMinutes(-30),
                executedAt.AddMinutes(-30), "synthetic-fixture/preparation"),
             new(execute, executionCommand, "M1", "Executed", executedAt, executedAt, "synthetic-fixture/execution")]);
        var grant = new ReplayCommandGrant("synthetic-DE-input", 4, "M1", "ORG", "decision", null, null, null, decision);
        var pinned = new SnapshotInputReferences(reference, reference, reference, reference, reference,
            reference, reference, reference, reference, reference, reference);
        var inputs = new EvaluationInputs("synthetic", calendar, pinned, reference,
            [new(grant.InputId, 4, calendar.CutoffFor(4), "M1", "decision", 0, "اصلاح آزمایشی شاخص", DecisionId: decision.DecisionId)],
            new("synthetic-decision-integration-v1", reference.Sha256, [grant], true), true);
        var settings = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DecisionFollowUp:TimeZone"] = "Asia/Tehran" }).Build();
        var processor = new ReplayDecisionInputs(db, versions, new ReplayOrganization(archive),
            new PostgreSqlScheduledReportStore(api), evidence, settings);

        // The same authority check must reject a forged approving manager.
        var refused = false;
        try
        {
            await processor.ApplyAsync(inputs with
            {
                CommandProfile = inputs.CommandProfile! with { Grants = [grant with { Decision = decision with { ConfirmedBy = "M2" } }] }
            }, 4, default);
        }
        catch (UnauthorizedAccessException)
        {
            refused = true;
        }
        check(refused, "Replay decision rejects an unauthorized confirming manager");

        var applied = await processor.ApplyAsync(inputs, 4, default);
        var id = Guid.Parse(applied[grant.InputId]);
        check((await processor.ApplyAsync(inputs, 4, default))[grant.InputId] == id.ToString(),
            "Replay confirmation pins the actual authorized prior KPI definition and recovers on retry");
        check((await processor.ApplyAsync(inputs, 5, default)).Count == 0 &&
            (await processor.ApplyAsync(inputs, 5, default)).Count == 0,
            "Replay records the prerequisite and execution receipt exactly once on their business day");

        var calendarCsv = "date,day_idx,jdate,jmonth,day_in_month,mdays,iwd,is_holiday\n" +
            string.Join('\n', Enumerable.Range(1, 7).Select(day => FormattableString.Invariant(
                $"{calendar.CutoffFor(day):yyyy-MM-dd},{day},fixture,fixture,{day},30,1,0"))) + "\n";
        using var calendarBytes = new MemoryStream(Encoding.UTF8.GetBytes(calendarCsv));
        using var targetBytes = new MemoryStream("jmonth,scope,target_million_toman\nfixture,ORG,20\n"u8.ToArray());
        var calendarRef = await archive.StoreAsync(calendarBytes, default);
        var targetRef = await archive.StoreAsync(targetBytes, default);
        var pins = new PinnedVersions(candidate.Id, "synthetic", "synthetic", targetRef.Sha256,
            calendarRef.Sha256, "synthetic");
        var later = new DailySnapshot(replay + "-effect", 8, calendar.CutoffFor(7), pins, [], [], []);
        var earlier = later with { Id = replay + "-before-execution", ReportDay = 5, Cutoff = calendar.CutoffFor(4) };
        await using (var seed = fixture.CreateCommand("""
            INSERT INTO snapshots.snapshots("Id","ReportDay","Payload","TraceId")
            VALUES(@later,8,@later_payload,repeat('1',32)),(@earlier,5,@earlier_payload,repeat('1',32));
            """))
        {
            seed.Parameters.AddWithValue("later", later.Id);
            seed.Parameters.AddWithValue("earlier", earlier.Id);
            seed.Parameters.AddWithValue("later_payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(later));
            seed.Parameters.AddWithValue("earlier_payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(earlier));
            await seed.ExecuteNonQueryAsync();
        }
        var worker = new PostgreSqlDecisionEffectStore(workerConnection);
        var cutoff = executedAt.AddDays(3);
        check((await worker.ReadReplayAsync(replay, earlier.Id, cutoff, default)).Count == 0 &&
            (await worker.ReadReplayAsync(replay, later.Id, executedAt.AddSeconds(-1), default)).Count == 0 &&
            (await worker.ReadReplayAsync(replay + "-other", later.Id, cutoff, default)).Count == 0,
            "Worker cannot read a future execution, future business-day receipt or another replay's decision");
        var executed = (await worker.ReadReplayAsync(replay, later.Id, cutoff, default)).Single();
        check(executed.DecisionId == id && executed.ExecutionRef == "synthetic-fixture/" + executionCommand &&
            executed.ExecutedAt == executedAt && executed.Criterion.Target.DefinitionId == "fixture-def" &&
            executed.Criterion.Guardrail.DefinitionId == "fixture-def",
            "Worker receives the immutable synthetic execution reference and exact confirmed KPI versions");

        var projection = await ProjectionData.CreateAsync(later, archive, calendarRef, targetRef);
        // Explicit synthetic observed values for the six-day window. No source
        // coverage for confounder checks is fabricated, so causal attribution must fail closed.
        var points = Enumerable.Range(2, 6).Select(day => new KpiPoint(calendar.CutoffFor(day), null,
            day < 5 ? 17m : 23m)).ToArray();
        var metric = new KpiDefinition("fixture-def", "KPI", "ORG", "آزمون", "count", 1, "threshold",
            20, 18, 15, 0, null, "M1", 0, "SELECT 1", "SELECT 1", ["fixture-source"], KpiWindow.Day, reference.Sha256);
        var run = new KpiRun(replay + "-effect-query", later.Id, metric.Id, metric.KpiId, metric.Unit,
            metric.Precision, projection.Hash, metric.PostgreSql, points, IntakeFingerprint.Of(points));
        var effects = new DecisionEffectRun(worker, settings);
        var reportOrganization = new ReportOrganization(organization);
        var definitions = new Dictionary<string, KpiDefinition> { [metric.KpiId] = metric };
        var facts = await effects.EvaluateAsync(projection, [run], definitions, reportOrganization, default, replay);
        var retry = await effects.EvaluateAsync(projection, [run], definitions, reportOrganization, default, replay);
        check(facts is [{ AssessmentStatus: "insufficient_data", Guardrail: { Breached: false, Value: 23m } }] &&
            retry.SequenceEqual(facts) && facts[0].ExecutionRef == executed.ExecutionRef,
            "Worker evaluates the synthetic observed outcome and guardrail without asserting unsupported causation");

        await using var verify = fixture.CreateCommand("""
            SELECT (SELECT count(*) FROM run_control.replay_decision_history WHERE replay_id=@replay)=2
                AND (SELECT count(*) FROM run_control.replay_effect_assessments WHERE replay_id=@replay
                    AND decision_id=@decision AND status='insufficient_data'
                    AND assessment->>'TargetMet'='true' AND (assessment->>'Baseline')::numeric=17
                    AND (assessment->>'Observed')::numeric=23 AND assessment->>'Direction' IS NULL)=1
                AND NOT EXISTS(SELECT 1 FROM decision_follow_up.effect_assessments WHERE decision_id=@decision)
            """);
        verify.Parameters.AddWithValue("replay", replay);
        verify.Parameters.AddWithValue("decision", id);
        check(await verify.ExecuteScalarAsync() is true,
            "Replay approval, execution and effect are durable and idempotent without product effect leakage");
    }
}
