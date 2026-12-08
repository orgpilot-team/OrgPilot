using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204223000_ReadSupplementaryResults")]
public sealed class ReadSupplementaryResults : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.read_completed_supplementary(p_job text,p_attempt int,p_token uuid,
            p_report text,p_context_hash text,p_authorization uuid)
        RETURNS TABLE(ordinal int,request_id text,request_json text,result_json text,provenance_json text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR NOT EXISTS (
                    SELECT 1 FROM report_analysis.input_contexts i
                    WHERE i.job_id = p_job AND i.context_ref = j.input_context_ref
                        AND i.context_hash = p_context_hash AND i.provenance->>'report_id' = p_report)
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available')
                THEN RETURN; END IF;
            -- Backend-only recovery data. The caller must reauthorize each
            -- actual selector and reproduce the stored result before delivery.
            RETURN QUERY SELECT a.ordinal,a.request_id,a.request_json,r.result_json::text,r.provenance::text
            FROM report_analysis.evidence_requests a
            JOIN report_analysis.evidence_request_results r ON r.request_id = a.request_id AND r.job_id = a.job_id
            WHERE a.job_id = p_job AND a.input_context_ref = j.input_context_ref
                AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp()
            ORDER BY a.ordinal;
        END
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.read_completed_supplementary(text,int,uuid,text,text,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_completed_supplementary(text,int,uuid,text,text,uuid)
            TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.read_completed_supplementary(text,int,uuid,text,text,uuid);
        """);
}
