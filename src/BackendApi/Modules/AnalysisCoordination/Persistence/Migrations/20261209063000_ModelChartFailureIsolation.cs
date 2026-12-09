using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

// Function-only compatibility migration: retain the accepted presentation intent
// when the optional chart fails its independent integrity check on delivery.
[DbContext(typeof(AgentJobDbContext))]
[Migration("20261209063000_ModelChartFailureIsolation")]
public sealed class ModelChartFailureIsolation : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION agent_jobs.read_question_status_with_chart(p_job text,p_actor text,p_org text,p_policy text)
            RETURNS TABLE (trusted_context jsonb,state text,result_ref text,receipt_ref text,failure_code text,
                payload_json text,trace_id text,chart_bundle_json text)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
            AS $function$
                SELECT CASE WHEN s.state='succeeded' AND q.chart_bundle_json IS NOT NULL
                        THEN e.context ELSE s.trusted_context END,
                    s.state,s.result_ref,s.receipt_ref,s.failure_code,s.payload_json,s.trace_id,
                    CASE WHEN v.valid_chart THEN q.chart_bundle_json END
                FROM agent_jobs.read_question_status(p_job,p_actor,p_org,p_policy) s
                LEFT JOIN agent_jobs.question_answers q ON q.job_id=p_job AND q.receipt_ref=s.receipt_ref
                CROSS JOIN LATERAL (SELECT agent_jobs.effective_question_chart_context(
                    p_job,q.candidate_ref,s.trusted_context) AS context) e
                CROSS JOIN LATERAL (SELECT s.state='succeeded' AND agent_jobs.question_chart_matches(
                    p_job,q.query_id,q.payload,e.context,q.chart_bundle_json,q.chart_bundle_hash) AS valid_chart) v
            $function$;
            """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION agent_jobs.read_question_status_with_chart(p_job text,p_actor text,p_org text,p_policy text)
            RETURNS TABLE (trusted_context jsonb,state text,result_ref text,receipt_ref text,failure_code text,
                payload_json text,trace_id text,chart_bundle_json text)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
            AS $function$
                SELECT CASE WHEN v.valid_chart THEN e.context ELSE s.trusted_context END,
                    s.state,s.result_ref,s.receipt_ref,s.failure_code,s.payload_json,s.trace_id,
                    CASE WHEN v.valid_chart THEN q.chart_bundle_json END
                FROM agent_jobs.read_question_status(p_job,p_actor,p_org,p_policy) s
                LEFT JOIN agent_jobs.question_answers q ON q.job_id=p_job AND q.receipt_ref=s.receipt_ref
                CROSS JOIN LATERAL (SELECT agent_jobs.effective_question_chart_context(
                    p_job,q.candidate_ref,s.trusted_context) AS context) e
                CROSS JOIN LATERAL (SELECT s.state='succeeded' AND agent_jobs.question_chart_matches(
                    p_job,q.query_id,q.payload,e.context,q.chart_bundle_json,q.chart_bundle_hash) AS valid_chart) v
            $function$;
            """);
}
