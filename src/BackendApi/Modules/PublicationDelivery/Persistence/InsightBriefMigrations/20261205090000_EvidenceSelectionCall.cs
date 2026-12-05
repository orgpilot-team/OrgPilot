using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261205090000_EvidenceSelectionCall")]
public sealed class EvidenceSelectionCall : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.read_evidence_selection_call(p_job text,p_attempt int,p_token uuid,
            p_ordinal int,p_call uuid)
        RETURNS TABLE(request_hash text,model text,output_bound int,completion text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal' OR p_ordinal IS NULL OR p_ordinal <= 0
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1'
                THEN RETURN; END IF;
            -- A completed logical call may originate in an earlier lease.
            -- Only Backend receives its exact untrusted completion for verification.
            RETURN QUERY SELECT m.request_hash,m.model,m.output_bound,m.completion
                FROM agent_jobs.model_calls m
                WHERE m.job_id = p_job AND m.call_id = p_call AND m.state = 'succeeded'
                    AND m.step_key = 'report-v1/evidence-selection/' || p_ordinal::text
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.read_evidence_selection_call(text,int,uuid,int,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_evidence_selection_call(text,int,uuid,int,uuid) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.read_evidence_selection_call(text,int,uuid,int,uuid);
        """);
}
