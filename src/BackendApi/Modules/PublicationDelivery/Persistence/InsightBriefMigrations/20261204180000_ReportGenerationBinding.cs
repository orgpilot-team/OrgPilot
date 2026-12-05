using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204180000_ReportGenerationBinding")]
public sealed class ReportGenerationBinding : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.read_generation_binding(p_job text, p_attempt int,
            p_token uuid, p_candidate text, p_call uuid)
        RETURNS TABLE (job_type text, input_context_ref text, input_json text, context_hash text,
            provenance_json text, candidate_ref text, candidate_hash text, candidate_payload text,
            call_id uuid, request_hash text, model text, output_bound int, completion text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF j.job_id IS NULL OR j.job_type NOT IN ('AnalyzeSignal', 'WriteManagerReport')
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1' THEN
                RETURN;
            END IF;
            RETURN QUERY
                SELECT j.job_type, i.context_ref, i.input_json::text, i.context_hash,
                    i.provenance::text, g.candidate_ref, g.payload_hash, g.payload::text,
                    m.call_id, m.request_hash, m.model, m.output_bound, m.completion
                FROM report_analysis.input_contexts i
                JOIN agent_jobs.candidates g ON g.job_id = i.job_id
                    AND g.input_context_ref = i.context_ref
                JOIN agent_jobs.model_calls m ON m.job_id = g.job_id
                    AND m.step_key = 'report-v1/generation/1'
                WHERE i.job_id = j.job_id AND i.context_ref = j.input_context_ref
                    AND g.candidate_ref = p_candidate AND g.candidate_kind = 'generation'
                    AND g.revision = 1 AND g.predecessor_ref IS NULL
                    AND m.call_id = p_call AND m.state = 'succeeded'
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $function$;
        REVOKE ALL ON FUNCTION report_analysis.read_generation_binding(text,int,uuid,text,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_generation_binding(text,int,uuid,text,uuid) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION report_analysis.read_generation_binding(text,int,uuid,text,uuid);");
}
