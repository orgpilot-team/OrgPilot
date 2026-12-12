using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.PublicationDelivery;

namespace OrgPilot.Acceptance;

internal static class ReportProposalPublicationFixture
{
    internal const string OptionId = "same-option";
    internal const string Analysis = """
        {"schema_version":"1.0","analysis_status":"completed","summary":null,"impact":[],
         "probable_causes":[],"alternative_causes":[],"limitations":[],
         "decision_options":[{"option_id":"same-option","action_fa":"بررسی وضعیت","expected_effect":null,
         "estimated_effect_ref":null,"cost_fa":null,"cost_ref":null,"risk_fa":"عدم قطعیت",
         "confidence":0.5,"proposed_owner_entity_id":"ORG","deadline_proposal":"2026-12-05",
         "success_metric_proposal":{"target_kpi_id":"KPI","target_entity_id":"ORG",
         "target_value_ref":null,"proposed_target_value":20,"comparison":"gte","measurement_window_days":3,
         "guardrails":[{"kpi_id":"KPI","entity_id":"ORG","limit_ref":null,"proposed_limit_value":15,
         "comparison":"gte"}]},"evidence_ids":[]}]}
        """;

    internal static async Task<LeasedAgentContext> SeedAsync(NpgsqlDataSource fixture, string runId,
        ScheduledReport report, ReportEvidenceRead read, string occurrenceResultId, int blockCount, string trace)
    {
        var context = new TrustedAgentJobContext(report.ActorId, "report-package", "monitor-performance", report.ScopeId,
            ReportAnalysisProjection.ScopeFingerprint(report.Snapshot, report.ScopeId, read.Canonical!.VisibleScopeIds),
            report.Snapshot.Id, report.Snapshot.OrganizationVersion, report.Snapshot.PolicyVersion,
            report.ConfigurationVersion, "1.0", "report-v1", [report.Id], report.Id);
        var json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
        var writer = runId + "/writer";
        // Seed completed evidence at the acceptance boundary without using a model provider.
        await using var seed = fixture.CreateCommand("""
            INSERT INTO agent_jobs.jobs(job_id,job_type,run_id,logical_key,input_context_ref,trusted_context,
                state,deadline_at,plan_sealed_at,trace_id,failure_code,finished_at)
            VALUES(@writer,'WriteManagerReport',@run,@writer,@writer,@writer_context,'failed',
                clock_timestamp()+interval '5 minutes',clock_timestamp(),@trace,'fixture',clock_timestamp());
            INSERT INTO report_analysis.insight_briefs(id,result_id,episode_id)
            VALUES(@run,@occurrence,'fixture-episode') ON CONFLICT (result_id,episode_id) DO NOTHING;

            INSERT INTO agent_jobs.jobs(job_id,job_type,run_id,logical_key,input_context_ref,trusted_context,
                state,deadline_at,plan_sealed_at,attempt_number,result_ref,validation_receipt_ref,trace_id,finished_at)
            SELECT id,'AnalyzeSignal',@run,id,id,@analyzer_context,'succeeded',
                clock_timestamp()+interval '5 minutes',clock_timestamp(),1,id,id,@trace,clock_timestamp()
            FROM unnest(@blocks) AS ids(id);
            INSERT INTO agent_jobs.dependencies(job_id,prerequisite_job_id,kind)
            SELECT @writer,id,'requires_completion' FROM unnest(@blocks) AS ids(id);
            INSERT INTO agent_jobs.attempts(job_id,attempt_number,lease_token,ended_at,outcome,trace_id)
            SELECT id,1,gen_random_uuid(),statement_timestamp()+interval '1 second','succeeded',@trace
            FROM unnest(@blocks) AS ids(id);
            INSERT INTO report_analysis.input_contexts(context_ref,job_id,revision,input_json,provenance,context_hash)
            SELECT id,id,1,'{}',jsonb_build_object('report_id',@report),repeat('a',64) FROM unnest(@blocks) AS ids(id);
            INSERT INTO agent_jobs.candidates(candidate_ref,job_id,attempt_number,candidate_kind,revision,
                predecessor_ref,input_context_ref,payload,payload_hash,trace_id)
            SELECT id,id,1,'generation',1,NULL,id,@analysis,repeat('a',64),@trace FROM unnest(@blocks) AS ids(id)
            UNION ALL
            SELECT id||'/review',id,1,'review',2,id,id,'{"verdict":"pass"}'::jsonb,repeat('b',64),@trace
            FROM unnest(@blocks) AS ids(id);
            INSERT INTO agent_jobs.model_calls(run_id,job_id,attempt_number,step_key,ordinal,request_hash,
                provider,model,input_bound,output_bound,input_rate,output_rate,reserved_usd,charged_usd,state,
                completion,trace_id,finished_at)
            SELECT @run,id,1,'fixture-review',1,repeat('b',64),'fixture','fixture',1,1,0,0,0,0,'succeeded',
                '{"verdict":"pass"}',@trace,clock_timestamp() FROM unnest(@blocks) AS ids(id);
            INSERT INTO report_analysis.validation_receipts(receipt_id,job_id,attempt_number,candidate_ref,
                candidate_hash,input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,
                review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
            SELECT job_id,job_id,1,job_id,repeat('a',64),job_id,'fixture',true,'[]','pass',job_id||'/review',
                call_id,'[]','{}','accepted',@trace FROM agent_jobs.model_calls WHERE run_id=@run AND step_key='fixture-review';
            INSERT INTO report_analysis.analysis_blocks(id,insight_brief_id,scope_fingerprint,policy_version,
                input_context_ref,contract_version,analysis_output,agent_job_ref,validation_receipt_ref,version)
            SELECT ids.id,b.id,@fingerprint,@policy,ids.id,'1.0',@analysis,ids.id,ids.id,
                (coalesce((SELECT max(a.version) FROM report_analysis.analysis_blocks a
                    WHERE a.insight_brief_id=b.id AND a.scope_fingerprint=@fingerprint),0)+ids.ordinal)::int
            FROM report_analysis.insight_briefs b CROSS JOIN unnest(@blocks) WITH ORDINALITY AS ids(id,ordinal)
            WHERE b.result_id=@occurrence AND b.episode_id='fixture-episode';
            """);
        seed.Parameters.AddWithValue("run", runId);
        seed.Parameters.AddWithValue("report", report.Id);
        seed.Parameters.AddWithValue("occurrence", occurrenceResultId);
        seed.Parameters.AddWithValue("writer", writer);
        seed.Parameters.AddWithValue("trace", trace);
        seed.Parameters.AddWithValue("policy", context.PolicyVersion);
        seed.Parameters.AddWithValue("fingerprint", context.ScopeFingerprint);
        seed.Parameters.AddWithValue("blocks", Enumerable.Range(1, blockCount).Select(index => BlockId(runId, index)).ToArray());
        seed.Parameters.AddWithValue("analysis", NpgsqlDbType.Jsonb, Analysis);
        seed.Parameters.AddWithValue("writer_context", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(context, json));
        seed.Parameters.AddWithValue("analyzer_context", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(context with { SubjectRef = "fixture-episode" }, json));
        await seed.ExecuteNonQueryAsync();
        return new(writer, "WriteManagerReport", writer, context, trace);
    }

    internal static string BlockId(string runId, int index) => $"{runId}/block/{index}";
}
