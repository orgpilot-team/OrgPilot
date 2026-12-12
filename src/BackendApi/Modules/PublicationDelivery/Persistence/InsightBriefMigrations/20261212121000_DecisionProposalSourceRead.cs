using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261212121000_DecisionProposalSourceRead")]
public sealed class DecisionProposalSourceRead : Migration
{
    // Historical cards have the exact validation receipt, but the live adoption listing is capped.
    // Apply the same approval, recipient and organization fences to an exact receipt lookup.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.read_decision_proposal_source(p_manager text,p_scope text,
            p_organization text,p_receipt text)
        RETURNS TABLE(block_id text,report_id text,snapshot_id text,policy_version text,scope_fingerprint text,
            validation_receipt_ref text,approved_options jsonb)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $body$
            SELECT b.id,i.provenance->>'report_id',j.trusted_context->>'snapshot_id',b.policy_version,
                b.scope_fingerprint,b.validation_receipt_ref,b.analysis_output->'decision_options'
            FROM report_analysis.analysis_blocks b
            JOIN agent_jobs.jobs j ON j.job_id=b.agent_job_ref
            JOIN report_analysis.validation_receipts v ON v.job_id=j.job_id AND v.receipt_id=b.validation_receipt_ref
            JOIN report_analysis.input_contexts i ON i.job_id=j.job_id AND i.context_ref=b.input_context_ref
            WHERE b.validation_receipt_ref=p_receipt
                AND j.job_type='AnalyzeSignal' AND j.state='succeeded' AND j.result_ref=b.id
                AND j.validation_receipt_ref=v.receipt_id AND v.status='accepted'
                AND v.deterministic_pass AND v.semantic_status='pass'
                AND j.trusted_context->>'actor_id'=p_manager AND j.trusted_context->>'scope_id'=p_scope
                AND j.trusted_context->>'organization_version'=p_organization
                AND j.trusted_context->>'resource'='report-package'
                AND j.trusted_context->>'purpose'='monitor-performance'
                AND j.trusted_context->>'scope_fingerprint'=b.scope_fingerprint
                AND j.trusted_context->'evidence_refs'=jsonb_build_array(i.provenance->>'report_id')
                AND b.contract_version='1.0' AND b.analysis_output->'decision_options'<>'[]'::jsonb
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.read_decision_proposal_source(text,text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_decision_proposal_source(text,text,text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION report_analysis.read_decision_proposal_source(text,text,text,text);");
}
