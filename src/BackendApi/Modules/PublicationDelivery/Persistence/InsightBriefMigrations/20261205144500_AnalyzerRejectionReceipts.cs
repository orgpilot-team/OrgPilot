using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261205144500_AnalyzerRejectionReceipts")]
public sealed class AnalyzerRejectionReceipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION report_analysis.record_analysis_rejection(p_job text,p_attempt int,p_token uuid,
            p_report text,p_candidate text,p_generation_call uuid,p_generation_hash text,
            p_review text,p_review_call uuid,p_review_hash text,p_context_hash text,p_authorization uuid,
            p_failed_rules jsonb,p_semantic_reason text)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            g record;
            v record;
            receipt text;
            recorded_findings jsonb := '[]'::jsonb;
            receipt_provenance jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal' OR
                jsonb_typeof(p_failed_rules) IS DISTINCT FROM 'array' OR
                NOT EXISTS (SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job AND e.agent_attempt_number = p_attempt
                        AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.scope_id = j.trusted_context->>'scope_id' AND e.outcome = 'available') THEN
                RETURN false;
            END IF;

            SELECT generation.* INTO g FROM (
                SELECT b.input_context_ref,b.context_hash,b.provenance_json,b.candidate_hash,b.request_hash,1 AS revision
                    FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call) b
                UNION ALL
                SELECT b.input_context_ref,b.context_hash,b.provenance_json,b.candidate_hash,b.request_hash,b.revision
                    FROM report_analysis.read_correction_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call) b
            ) generation;
            IF NOT FOUND OR g.context_hash IS DISTINCT FROM p_context_hash OR
                g.request_hash IS DISTINCT FROM p_generation_hash OR
                g.provenance_json::jsonb->>'report_id' IS DISTINCT FROM p_report THEN
                RETURN false;
            END IF;

            receipt_provenance := jsonb_build_object('report_id',p_report,'context_hash',g.context_hash,
                'generation_call_ref',p_generation_call,'generation_request_hash',p_generation_hash,
                'contract_version',j.trusted_context->>'contract_version',
                'policy_version',j.trusted_context->>'policy_version','prompt_version',j.trusted_context->>'prompt_version');
            IF p_semantic_reason IS NULL THEN
                IF p_review IS NOT NULL OR p_review_call IS NOT NULL OR p_review_hash IS NOT NULL OR
                    p_failed_rules = '[]'::jsonb THEN RETURN false; END IF;
            ELSE
                IF p_semantic_reason NOT IN ('reject','insufficient_evidence','needs_correction') OR
                    (p_semantic_reason = 'needs_correction' AND g.revision = 1) OR p_failed_rules <> '[]'::jsonb THEN
                    RETURN false;
                END IF;
                SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,
                    p_review,p_review_call);
                IF NOT FOUND OR v.input_context_ref <> g.input_context_ref OR
                    v.request_hash IS DISTINCT FROM p_review_hash OR
                    v.review_payload::jsonb->>'verdict' IS DISTINCT FROM p_semantic_reason THEN
                    RETURN false;
                END IF;
                recorded_findings := v.review_payload::jsonb->'findings';
                IF jsonb_typeof(recorded_findings) IS DISTINCT FROM 'array' OR recorded_findings = '[]'::jsonb THEN
                    RETURN false;
                END IF;
                receipt_provenance := receipt_provenance || jsonb_build_object('review_hash',v.review_hash,
                    'review_request_hash',p_review_hash,'review_prompt_version','semantic-review-v1');
            END IF;

            receipt := p_job || '/validation/rejected/' || g.revision::text;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() OR
                EXISTS (SELECT 1 FROM report_analysis.validation_receipts r WHERE r.job_id = p_job
                    AND r.candidate_ref = p_candidate AND r.status = 'accepted') THEN
                RETURN false;
            END IF;

            INSERT INTO report_analysis.validation_receipts(receipt_id,job_id,attempt_number,candidate_ref,candidate_hash,
                input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,semantic_reason,
                review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
            VALUES(receipt,p_job,p_attempt,p_candidate,g.candidate_hash,g.input_context_ref,'1.0',
                p_semantic_reason IS NOT NULL,p_failed_rules,
                CASE WHEN p_semantic_reason IS NULL THEN 'not-run' ELSE 'reject' END,p_semantic_reason,
                p_review,p_review_call,recorded_findings,
                receipt_provenance || jsonb_build_object('authorization_receipt',p_authorization),
                'rejected',j.trace_id)
            ON CONFLICT (receipt_id) DO NOTHING;

            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Agent lease expired during rejection receipt write' USING ERRCODE = '55000';
            END IF;

            RETURN EXISTS (SELECT 1 FROM report_analysis.validation_receipts r WHERE r.receipt_id = receipt
                AND r.candidate_hash = g.candidate_hash AND r.input_context_ref = g.input_context_ref
                AND r.failed_rules = p_failed_rules AND r.semantic_reason IS NOT DISTINCT FROM p_semantic_reason
                AND r.review_candidate_ref IS NOT DISTINCT FROM p_review AND r.review_call_id IS NOT DISTINCT FROM p_review_call
                AND r.findings = recorded_findings AND r.provenance - 'authorization_receipt' = receipt_provenance
                AND r.status = 'rejected');
        END
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.record_analysis_rejection(text,int,uuid,text,text,uuid,text,
            text,uuid,text,text,uuid,jsonb,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.record_analysis_rejection(text,int,uuid,text,text,uuid,text,
            text,uuid,text,text,uuid,jsonb,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.record_analysis_rejection(text,int,uuid,text,text,uuid,text,
            text,uuid,text,text,uuid,jsonb,text);
        """);
}
