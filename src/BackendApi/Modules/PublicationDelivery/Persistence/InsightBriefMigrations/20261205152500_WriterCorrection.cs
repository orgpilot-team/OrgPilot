using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261205152500_WriterCorrection")]
public sealed class WriterCorrection : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.read_writer_correction(p_job text,p_attempt int,p_token uuid,
            p_candidate text,p_call uuid)
        RETURNS TABLE(job_type text,input_context_ref text,input_json text,context_hash text,provenance_json text,
            candidate_ref text,candidate_hash text,candidate_payload text,call_id uuid,request_hash text,model text,
            output_bound int,completion text,correction_prompt text,revision int,correction_receipt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'WriteManagerReport' THEN RETURN; END IF;
            RETURN QUERY
                SELECT j.job_type,i.context_ref,i.input_json::text,i.context_hash,i.provenance::text,
                    c.candidate_ref,c.payload_hash,c.payload::text,m.call_id,m.request_hash,m.model,m.output_bound,
                    m.completion,r.provenance->>'correction_prompt',c.revision,r.receipt_id
                FROM report_analysis.input_contexts i
                JOIN report_analysis.validation_receipts r ON r.job_id = i.job_id AND r.input_context_ref = i.context_ref
                    AND r.status = 'needs-correction' AND r.receipt_id = p_job || '/validation/correction/1'
                JOIN agent_jobs.candidates c ON c.job_id = i.job_id AND c.input_context_ref = i.context_ref
                    AND c.predecessor_ref = r.candidate_ref AND c.revision = (r.provenance->>'correction_revision')::int
                    AND c.candidate_kind = 'correction'
                JOIN agent_jobs.model_calls m ON m.job_id = c.job_id AND m.step_key = 'report-v1/correction/1'
                    AND m.model = r.provenance->>'model'
                WHERE i.job_id = p_job AND i.context_ref = j.input_context_ref
                    AND i.context_hash = r.provenance->>'context_hash'
                    AND c.candidate_ref = p_candidate AND m.call_id = p_call AND m.state = 'succeeded'
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;

        REVOKE ALL ON FUNCTION report_analysis.read_writer_correction(text,int,uuid,text,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_writer_correction(text,int,uuid,text,uuid) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(
        "DROP FUNCTION report_analysis.read_writer_correction(text,int,uuid,text,uuid);");
}
