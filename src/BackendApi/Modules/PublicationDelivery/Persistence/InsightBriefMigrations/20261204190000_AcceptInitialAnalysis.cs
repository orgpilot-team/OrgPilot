using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204190000_AcceptInitialAnalysis")]
public sealed class AcceptInitialAnalysis : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Recover a lost acceptance response without reopening a terminal job or
        -- reading business content. The original finishing fence and exact call
        -- identities are required; a different request cannot reuse this receipt.
        CREATE FUNCTION report_analysis.read_accepted_analysis(p_job text, p_attempt int, p_token uuid,
            p_report text, p_candidate text, p_generation_call uuid, p_generation_hash text,
            p_review text, p_review_call uuid, p_review_hash text)
        RETURNS TABLE (result_ref text, receipt_ref text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT j.result_ref, r.receipt_id
            FROM agent_jobs.jobs j
            JOIN agent_jobs.attempts a ON a.job_id = j.job_id AND a.attempt_number = j.attempt_number
            JOIN report_analysis.validation_receipts r ON r.job_id = j.job_id
                AND r.receipt_id = j.validation_receipt_ref
            JOIN report_analysis.analysis_blocks b ON b.agent_job_ref = j.job_id
                AND b.id = j.result_ref AND b.validation_receipt_ref = r.receipt_id
            WHERE j.job_id = p_job AND j.job_type = 'AnalyzeSignal' AND j.state = 'succeeded'
                AND a.attempt_number = p_attempt AND a.lease_token = p_token AND a.outcome = 'succeeded'
                AND r.attempt_number = p_attempt AND r.status = 'accepted'
                AND r.candidate_ref = p_candidate AND r.provenance->>'report_id' = p_report
                AND r.provenance->>'generation_call_id' = p_generation_call::text
                AND r.provenance->>'generation_request_hash' = p_generation_hash
                AND r.review_candidate_ref IS NOT DISTINCT FROM p_review
                AND r.review_call_id IS NOT DISTINCT FROM p_review_call
                AND r.provenance->>'review_request_hash' IS NOT DISTINCT FROM p_review_hash
        $body$;

        -- Called only by the Backend after all deterministic and required
        -- semantic gates. Recheck persisted identities, the latest scoped read
        -- receipt and the current fence at the single acceptance write boundary.
        CREATE FUNCTION report_analysis.accept_initial_analysis(p_job text, p_attempt int, p_token uuid,
            p_report text, p_candidate text, p_generation_call uuid, p_generation_hash text,
            p_review text, p_review_call uuid, p_review_hash text,
            p_context_hash text, p_authorization_receipt uuid)
        RETURNS TABLE (result_ref text, receipt_ref text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            g record;
            v record;
            context_row report_analysis.input_contexts%ROWTYPE;
            output_json jsonb;
            review_json jsonb;
            brief_id text;
            block_id text;
            validation_id text;
            block_version int;
            semantic_status text;
            semantic_reason text;
            accepted_at timestamptz;
            receipt_provenance jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF j.job_id IS NULL THEN
                RETURN QUERY SELECT * FROM report_analysis.read_accepted_analysis(p_job,p_attempt,p_token,
                    p_report,p_candidate,p_generation_call,p_generation_hash,p_review,p_review_call,p_review_hash);
                RETURN;
            END IF;
            IF j.job_type <> 'AnalyzeSignal' THEN RETURN; END IF;

            SELECT * INTO g FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call);
            IF NOT FOUND OR g.job_type <> 'AnalyzeSignal' OR g.context_hash IS DISTINCT FROM p_context_hash
                OR g.request_hash IS DISTINCT FROM p_generation_hash THEN RETURN; END IF;
            SELECT i.* INTO STRICT context_row FROM report_analysis.input_contexts i
                WHERE i.context_ref = j.input_context_ref AND i.job_id = p_job;
            IF context_row.provenance->>'report_id' IS DISTINCT FROM p_report
                OR context_row.provenance->>'scope_fingerprint' IS DISTINCT FROM j.trusted_context->>'scope_fingerprint'
                OR context_row.provenance->>'policy_version' IS DISTINCT FROM j.trusted_context->>'policy_version'
                OR context_row.provenance->>'episode_id' IS DISTINCT FROM j.trusted_context->>'subject_ref'
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization_receipt AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available')
                THEN RETURN;
            END IF;

            output_json := g.candidate_payload::jsonb;
            IF output_json IS DISTINCT FROM g.completion::jsonb
                OR output_json->>'schema_version' IS DISTINCT FROM '1.0' THEN RETURN; END IF;

            IF p_review IS NULL AND p_review_call IS NULL AND p_review_hash IS NULL THEN
                -- Only a genuinely claim-free candidate can skip semantic review.
                -- A limitation is a model-authored claim too.
                IF output_json->'summary' IS DISTINCT FROM 'null'::jsonb
                    OR output_json->'impact' IS DISTINCT FROM '[]'::jsonb
                    OR output_json->'probable_causes' IS DISTINCT FROM '[]'::jsonb
                    OR output_json->'alternative_causes' IS DISTINCT FROM '[]'::jsonb
                    OR output_json->'decision_options' IS DISTINCT FROM '[]'::jsonb
                    OR output_json->'limitations' IS DISTINCT FROM '[]'::jsonb
                    OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision > 1)
                    THEN RETURN;
                END IF;
                semantic_status := 'not-required';
                semantic_reason := 'no-model-authored-claims';
            ELSIF p_review IS NOT NULL AND p_review_call IS NOT NULL AND p_review_hash IS NOT NULL THEN
                SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,p_review,p_review_call);
                IF NOT FOUND OR v.request_hash IS DISTINCT FROM p_review_hash
                    OR v.candidate_hash IS DISTINCT FROM g.candidate_hash
                    OR v.model IS DISTINCT FROM g.model
                    OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision > 2)
                    THEN RETURN;
                END IF;
                review_json := v.review_payload::jsonb;
                IF review_json IS DISTINCT FROM v.completion::jsonb
                    OR review_json->>'schema_version' IS DISTINCT FROM '1.0'
                    OR review_json->>'verdict' IS DISTINCT FROM 'pass'
                    OR review_json->'findings' IS DISTINCT FROM '[]'::jsonb THEN RETURN; END IF;
                semantic_status := 'pass';
            ELSE
                RETURN;
            END IF;

            -- One logical brief per persisted occurrence. Serialize version
            -- allocation on that existing aggregate row, even across scopes.
            INSERT INTO report_analysis.insight_briefs(id,result_id,episode_id)
            VALUES ('brief-' || encode(sha256(convert_to(jsonb_build_array(
                context_row.provenance->>'result_id',context_row.provenance->>'episode_id')::text,'UTF8')),'hex'),
                context_row.provenance->>'result_id',context_row.provenance->>'episode_id')
            ON CONFLICT(result_id,episode_id) DO NOTHING;
            SELECT b.id INTO STRICT brief_id FROM report_analysis.insight_briefs b
                WHERE b.result_id = context_row.provenance->>'result_id'
                    AND b.episode_id = context_row.provenance->>'episode_id' FOR UPDATE;
            SELECT coalesce(max(b.version),0) + 1 INTO block_version FROM report_analysis.analysis_blocks b
                WHERE b.insight_brief_id = brief_id AND b.scope_fingerprint = j.trusted_context->>'scope_fingerprint';

            block_id := p_job || '/analysis-block';
            validation_id := p_job || '/validation/1';
            receipt_provenance := jsonb_build_object(
                'report_id',p_report,'context_hash',p_context_hash,'authorization_receipt',p_authorization_receipt,
                'generation_call_id',p_generation_call,'generation_request_hash',p_generation_hash,
                'review_request_hash',p_review_hash,'prompt_version',j.trusted_context->>'prompt_version',
                'contract_version',j.trusted_context->>'contract_version','model',g.model);

            INSERT INTO report_analysis.validation_receipts(receipt_id,job_id,attempt_number,candidate_ref,
                candidate_hash,input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,
                semantic_reason,review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
            VALUES(validation_id,p_job,p_attempt,p_candidate,g.candidate_hash,j.input_context_ref,'1.0',
                true,'[]',semantic_status,semantic_reason,p_review,p_review_call,'[]',receipt_provenance,'accepted',j.trace_id);

            INSERT INTO report_analysis.analysis_blocks(id,insight_brief_id,scope_fingerprint,policy_version,
                input_context_ref,contract_version,analysis_output,agent_job_ref,validation_receipt_ref,version)
            VALUES(block_id,brief_id,j.trusted_context->>'scope_fingerprint',j.trusted_context->>'policy_version',
                j.input_context_ref,j.trusted_context->>'contract_version',output_json,p_job,validation_id,block_version);

            accepted_at := clock_timestamp();
            IF j.lease_until <= accepted_at OR j.deadline_at <= accepted_at THEN
                RAISE EXCEPTION 'Agent lease expired before acceptance' USING ERRCODE = '55000';
            END IF;
            UPDATE agent_jobs.attempts a SET ended_at = accepted_at, outcome = 'succeeded'
                WHERE a.job_id = p_job AND a.attempt_number = p_attempt
                    AND a.lease_token = p_token AND a.ended_at IS NULL;
            IF NOT FOUND THEN RAISE EXCEPTION 'Current acceptance attempt not open'; END IF;
            UPDATE agent_jobs.jobs x SET state = 'succeeded', result_ref = block_id,
                validation_receipt_ref = validation_id, lease_until = NULL, lease_token = NULL, finished_at = accepted_at
                WHERE x.job_id = p_job;
            RETURN QUERY SELECT block_id, validation_id;
        END
        $body$;

        REVOKE ALL ON FUNCTION report_analysis.read_accepted_analysis(text,int,uuid,text,text,uuid,text,text,uuid,text),
            report_analysis.accept_initial_analysis(text,int,uuid,text,text,uuid,text,text,uuid,text,text,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_accepted_analysis(text,int,uuid,text,text,uuid,text,text,uuid,text),
            report_analysis.accept_initial_analysis(text,int,uuid,text,text,uuid,text,text,uuid,text,text,uuid) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.accept_initial_analysis(text,int,uuid,text,text,uuid,text,text,uuid,text,text,uuid);
        DROP FUNCTION report_analysis.read_accepted_analysis(text,int,uuid,text,text,uuid,text,text,uuid,text);
        """);
}
