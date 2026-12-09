using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261204233000_BindFinalAnalysisInput")]
public sealed class BindFinalAnalysisInput : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- The durable job's original anchor never changes. A supplemented
        -- job must use its sealed final revision; an unfinished journal has
        -- no eligible model input. Jobs without supplementary reads retain
        -- compatibility with the original immutable projection.
        CREATE FUNCTION report_analysis.model_input_ref(p_job text,p_initial text)
        RETURNS text LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT coalesce(
                (SELECT i.context_ref FROM report_analysis.input_contexts i
                    WHERE i.job_id = p_job AND i.revision = 2),
                CASE WHEN NOT EXISTS (SELECT 1 FROM report_analysis.evidence_requests a WHERE a.job_id = p_job)
                    THEN p_initial END)
        $body$;
        REVOKE ALL ON FUNCTION report_analysis.model_input_ref(text,text) FROM PUBLIC;

        CREATE OR REPLACE FUNCTION report_analysis.read_generation_binding(p_job text, p_attempt int,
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
                    AND g.input_context_ref = j.input_context_ref
                JOIN agent_jobs.model_calls m ON m.job_id = g.job_id
                    AND m.step_key = 'report-v1/generation/1'
                WHERE i.job_id = j.job_id AND i.context_ref = report_analysis.model_input_ref(p_job,j.input_context_ref)
                    AND g.candidate_ref = p_candidate AND g.candidate_kind = 'generation'
                    AND g.revision = 1 AND g.predecessor_ref IS NULL
                    AND m.call_id = p_call AND m.state = 'succeeded'
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $function$;

        CREATE OR REPLACE FUNCTION report_analysis.read_review_binding(p_job text, p_attempt int,
            p_token uuid, p_candidate text, p_review text, p_call uuid)
        RETURNS TABLE (job_type text, input_context_ref text, input_json text,
            candidate_ref text, candidate_hash text, candidate_payload text, revision int,
            review_ref text, review_hash text, review_payload text, call_id uuid,
            request_hash text, model text, output_bound int, completion text)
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
                SELECT j.job_type, i.context_ref, i.input_json::text,
                    g.candidate_ref, g.payload_hash, g.payload::text, g.revision,
                    v.candidate_ref, v.payload_hash, v.payload::text, m.call_id,
                    m.request_hash, m.model, m.output_bound, m.completion
                FROM report_analysis.input_contexts i
                JOIN agent_jobs.candidates g ON g.job_id = i.job_id
                    AND g.input_context_ref = j.input_context_ref
                JOIN agent_jobs.candidates v ON v.job_id = g.job_id
                    AND v.input_context_ref = j.input_context_ref
                    AND v.predecessor_ref = g.candidate_ref AND v.revision = g.revision + 1
                JOIN agent_jobs.model_calls m ON m.job_id = g.job_id
                    AND m.step_key = 'semantic-review-v1/candidate/' || g.revision::text
                WHERE i.job_id = j.job_id AND i.context_ref = report_analysis.model_input_ref(p_job,j.input_context_ref)
                    AND g.candidate_ref = p_candidate AND g.candidate_kind IN ('generation','correction')
                    AND v.candidate_ref = p_review AND v.candidate_kind = 'review'
                    AND m.call_id = p_call AND m.state = 'succeeded'
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $function$;

        CREATE OR REPLACE FUNCTION report_analysis.read_correction_binding(p_job text,p_attempt int,p_token uuid,
            p_candidate text,p_call uuid)
        RETURNS TABLE(job_type text,input_context_ref text,input_json text,context_hash text,provenance_json text,
            candidate_ref text,candidate_hash text,candidate_payload text,call_id uuid,request_hash text,model text,
            output_bound int,completion text,correction_prompt text,revision int,correction_receipt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1' THEN RETURN; END IF;
            RETURN QUERY SELECT j.job_type,i.context_ref,i.input_json::text,i.context_hash,i.provenance::text,
                c.candidate_ref,c.payload_hash,c.payload::text,m.call_id,m.request_hash,m.model,m.output_bound,m.completion,
                r.provenance->>'correction_prompt',c.revision,r.receipt_id
            FROM report_analysis.input_contexts i
            JOIN report_analysis.validation_receipts r ON r.job_id = i.job_id AND r.input_context_ref = i.context_ref
                AND r.status = 'needs-correction' AND r.receipt_id = p_job || '/validation/correction/1'
            JOIN agent_jobs.candidates c ON c.job_id = i.job_id AND c.input_context_ref = j.input_context_ref
                AND c.predecessor_ref = r.candidate_ref AND c.revision = (r.provenance->>'correction_revision')::int
                AND c.candidate_kind = 'correction'
            JOIN agent_jobs.model_calls m ON m.job_id = c.job_id AND m.step_key = 'report-v1/correction/1'
                AND m.model = r.provenance->>'model'
            WHERE i.job_id = j.job_id AND i.context_ref = report_analysis.model_input_ref(p_job,j.input_context_ref)
                AND i.context_hash = r.provenance->>'context_hash'
                AND c.candidate_ref = p_candidate AND m.call_id = p_call AND m.state = 'succeeded'
                AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.prepare_analysis_correction(p_job text,p_attempt int,p_token uuid,
            p_report text,p_candidate text,p_generation_call uuid,p_generation_hash text,
            p_review text,p_review_call uuid,p_review_hash text,p_context_hash text,p_authorization uuid,
            p_failed_rules jsonb,p_prompt text)
        RETURNS TABLE(receipt_ref text, revision int, predecessor_ref text, prompt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            g record;
            v record;
            prior report_analysis.validation_receipts%ROWTYPE;
            repair_id text;
            repair_revision int;
            semantic_status text;
            review_findings jsonb;
            provenance jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal' OR p_prompt IS NULL
                OR btrim(p_prompt) = '' OR octet_length(p_prompt) > 32768
                OR jsonb_typeof(p_failed_rules) IS DISTINCT FROM 'array' THEN RETURN; END IF;
            SELECT * INTO g FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call);
            IF NOT FOUND OR g.context_hash IS DISTINCT FROM p_context_hash
                OR g.request_hash IS DISTINCT FROM p_generation_hash
                OR g.provenance_json::jsonb->>'report_id' IS DISTINCT FROM p_report
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available') THEN RETURN; END IF;

            IF p_review IS NULL AND p_review_call IS NULL AND p_review_hash IS NULL
                AND p_failed_rules <> '[]'::jsonb THEN
                repair_revision := 2;
                semantic_status := 'not-run';
                review_findings := '[]'::jsonb;
            ELSIF p_review IS NOT NULL AND p_review_call IS NOT NULL AND p_review_hash IS NOT NULL
                AND p_failed_rules = '[]'::jsonb THEN
                SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,p_review,p_review_call);
                IF NOT FOUND OR v.request_hash IS DISTINCT FROM p_review_hash OR v.model IS DISTINCT FROM g.model
                    OR v.candidate_hash IS DISTINCT FROM g.candidate_hash
                    OR v.input_context_ref IS DISTINCT FROM g.input_context_ref
                    OR v.review_payload::jsonb IS DISTINCT FROM v.completion::jsonb
                    OR v.review_payload::jsonb->>'verdict' IS DISTINCT FROM 'needs_correction' THEN RETURN; END IF;
                repair_revision := 3;
                semantic_status := 'reject';
                review_findings := v.review_payload::jsonb->'findings';
            ELSE RETURN; END IF;

            repair_id := p_job || '/validation/correction/1';
            provenance := jsonb_build_object('report_id',p_report,'context_hash',p_context_hash,
                'generation_call_id',p_generation_call,'generation_request_hash',p_generation_hash,
                'review_request_hash',p_review_hash,'model',g.model,
                'correction_revision',repair_revision,'correction_prompt',p_prompt,
                'prompt_version',j.trusted_context->>'prompt_version','contract_version',j.trusted_context->>'contract_version');
            SELECT r.* INTO prior FROM report_analysis.validation_receipts r WHERE r.receipt_id = repair_id;
            IF FOUND THEN
                IF prior.job_id = p_job AND prior.status = 'needs-correction'
                    AND prior.candidate_ref = p_candidate AND prior.candidate_hash = g.candidate_hash
                    AND prior.input_context_ref = g.input_context_ref
                    AND prior.review_candidate_ref IS NOT DISTINCT FROM p_review
                    AND prior.review_call_id IS NOT DISTINCT FROM p_review_call
                    AND prior.failed_rules = p_failed_rules AND prior.findings = review_findings
                    AND (prior.provenance - 'authorization_receipt') = provenance THEN
                    RETURN QUERY SELECT repair_id,repair_revision,p_candidate,p_prompt;
                END IF;
                RETURN;
            END IF;
            IF EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision >= repair_revision)
                OR EXISTS (SELECT 1 FROM report_analysis.validation_receipts r WHERE r.job_id = p_job AND r.status = 'needs-correction')
                OR j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN RETURN; END IF;
            INSERT INTO report_analysis.validation_receipts(receipt_id,job_id,attempt_number,candidate_ref,
                candidate_hash,input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,
                semantic_reason,review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
            VALUES(repair_id,p_job,p_attempt,p_candidate,g.candidate_hash,g.input_context_ref,'1.0',
                p_review IS NOT NULL,p_failed_rules,semantic_status,'needs-correction',p_review,p_review_call,
                review_findings,provenance || jsonb_build_object('authorization_receipt',p_authorization),
                'needs-correction',j.trace_id);
            RETURN QUERY SELECT repair_id,repair_revision,p_candidate,p_prompt;
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.accept_initial_analysis(p_job text, p_attempt int, p_token uuid,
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

            SELECT x.*, 1 AS revision, NULL::text AS correction_receipt INTO g
                FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call) x;
            IF NOT FOUND THEN
                SELECT x.job_type,x.input_context_ref,x.input_json,x.context_hash,x.provenance_json,
                    x.candidate_ref,x.candidate_hash,x.candidate_payload,x.call_id,x.request_hash,
                    x.model,x.output_bound,x.completion,x.revision,x.correction_receipt INTO g
                FROM report_analysis.read_correction_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call) x;
            END IF;
            IF NOT FOUND OR g.job_type <> 'AnalyzeSignal' OR g.context_hash IS DISTINCT FROM p_context_hash
                OR g.request_hash IS DISTINCT FROM p_generation_hash
                OR (g.revision = 1 AND EXISTS (SELECT 1 FROM report_analysis.validation_receipts r
                    WHERE r.job_id = p_job AND r.status = 'needs-correction')) THEN RETURN; END IF;
            SELECT i.* INTO STRICT context_row FROM report_analysis.input_contexts i
                WHERE i.context_ref = g.input_context_ref AND i.job_id = p_job;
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
                    OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision > g.revision)
                    THEN RETURN;
                END IF;
                semantic_status := 'not-required';
                semantic_reason := 'no-model-authored-claims';
            ELSIF p_review IS NOT NULL AND p_review_call IS NOT NULL AND p_review_hash IS NOT NULL THEN
                SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,p_review,p_review_call);
                IF NOT FOUND OR v.request_hash IS DISTINCT FROM p_review_hash
                    OR v.candidate_hash IS DISTINCT FROM g.candidate_hash
                    OR v.input_context_ref IS DISTINCT FROM g.input_context_ref
                    OR v.model IS DISTINCT FROM g.model
                    OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision > g.revision + 1)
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
                'review_request_hash',p_review_hash,'correction_receipt_ref',g.correction_receipt,'prompt_version',j.trusted_context->>'prompt_version',
                'contract_version',j.trusted_context->>'contract_version','model',g.model);

            INSERT INTO report_analysis.validation_receipts(receipt_id,job_id,attempt_number,candidate_ref,
                candidate_hash,input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,
                semantic_reason,review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
            VALUES(validation_id,p_job,p_attempt,p_candidate,g.candidate_hash,g.input_context_ref,'1.0',
                true,'[]',semantic_status,semantic_reason,p_review,p_review_call,'[]',receipt_provenance,'accepted',j.trace_id);

            INSERT INTO report_analysis.analysis_blocks(id,insight_brief_id,scope_fingerprint,policy_version,
                input_context_ref,contract_version,analysis_output,agent_job_ref,validation_receipt_ref,version)
            VALUES(block_id,brief_id,j.trusted_context->>'scope_fingerprint',j.trusted_context->>'policy_version',
                g.input_context_ref,j.trusted_context->>'contract_version',output_json,p_job,validation_id,block_version);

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
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION report_analysis.read_generation_binding(p_job text, p_attempt int,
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
            -- A sealed context must not be validated against its old projection.
            IF EXISTS (SELECT 1 FROM report_analysis.input_contexts i WHERE i.job_id = p_job AND i.revision = 2)
                THEN RETURN; END IF;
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

        CREATE OR REPLACE FUNCTION report_analysis.read_review_binding(p_job text, p_attempt int,
            p_token uuid, p_candidate text, p_review text, p_call uuid)
        RETURNS TABLE (job_type text, input_context_ref text, input_json text,
            candidate_ref text, candidate_hash text, candidate_payload text, revision int,
            review_ref text, review_hash text, review_payload text, call_id uuid,
            request_hash text, model text, output_bound int, completion text)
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
                SELECT j.job_type, i.context_ref, i.input_json::text,
                    g.candidate_ref, g.payload_hash, g.payload::text, g.revision,
                    v.candidate_ref, v.payload_hash, v.payload::text, m.call_id,
                    m.request_hash, m.model, m.output_bound, m.completion
                FROM report_analysis.input_contexts i
                JOIN agent_jobs.candidates g ON g.job_id = i.job_id
                    AND g.input_context_ref = i.context_ref
                JOIN agent_jobs.candidates v ON v.job_id = g.job_id
                    AND v.input_context_ref = i.context_ref
                    AND v.predecessor_ref = g.candidate_ref AND v.revision = g.revision + 1
                JOIN agent_jobs.model_calls m ON m.job_id = g.job_id
                    AND m.step_key = 'semantic-review-v1/candidate/' || g.revision::text
                WHERE i.job_id = j.job_id AND i.context_ref = j.input_context_ref
                    AND g.candidate_ref = p_candidate AND g.candidate_kind IN ('generation','correction')
                    AND v.candidate_ref = p_review AND v.candidate_kind = 'review'
                    AND m.call_id = p_call AND m.state = 'succeeded'
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $function$;

        CREATE OR REPLACE FUNCTION report_analysis.read_correction_binding(p_job text,p_attempt int,p_token uuid,
            p_candidate text,p_call uuid)
        RETURNS TABLE(job_type text,input_context_ref text,input_json text,context_hash text,provenance_json text,
            candidate_ref text,candidate_hash text,candidate_payload text,call_id uuid,request_hash text,model text,
            output_bound int,completion text,correction_prompt text,revision int,correction_receipt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal'
                OR j.trusted_context->>'contract_version' IS DISTINCT FROM '1.0'
                OR j.trusted_context->>'prompt_version' IS DISTINCT FROM 'report-v1' THEN RETURN; END IF;
            -- A sealed context must not be validated against its old projection.
            IF EXISTS (SELECT 1 FROM report_analysis.input_contexts i WHERE i.job_id = p_job AND i.revision = 2)
                THEN RETURN; END IF;
            RETURN QUERY SELECT j.job_type,i.context_ref,i.input_json::text,i.context_hash,i.provenance::text,
                c.candidate_ref,c.payload_hash,c.payload::text,m.call_id,m.request_hash,m.model,m.output_bound,m.completion,
                r.provenance->>'correction_prompt',c.revision,r.receipt_id
            FROM report_analysis.input_contexts i
            JOIN report_analysis.validation_receipts r ON r.job_id = i.job_id AND r.input_context_ref = i.context_ref
                AND r.status = 'needs-correction' AND r.receipt_id = p_job || '/validation/correction/1'
            JOIN agent_jobs.candidates c ON c.job_id = i.job_id AND c.input_context_ref = i.context_ref
                AND c.predecessor_ref = r.candidate_ref AND c.revision = (r.provenance->>'correction_revision')::int
                AND c.candidate_kind = 'correction'
            JOIN agent_jobs.model_calls m ON m.job_id = c.job_id AND m.step_key = 'report-v1/correction/1'
                AND m.model = r.provenance->>'model'
            WHERE i.job_id = j.job_id AND i.context_ref = j.input_context_ref
                AND i.context_hash = r.provenance->>'context_hash'
                AND c.candidate_ref = p_candidate AND m.call_id = p_call AND m.state = 'succeeded'
                AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.prepare_analysis_correction(p_job text,p_attempt int,p_token uuid,
            p_report text,p_candidate text,p_generation_call uuid,p_generation_hash text,
            p_review text,p_review_call uuid,p_review_hash text,p_context_hash text,p_authorization uuid,
            p_failed_rules jsonb,p_prompt text)
        RETURNS TABLE(receipt_ref text, revision int, predecessor_ref text, prompt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            g record;
            v record;
            prior report_analysis.validation_receipts%ROWTYPE;
            repair_id text;
            repair_revision int;
            semantic_status text;
            review_findings jsonb;
            provenance jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnalyzeSignal' OR p_prompt IS NULL
                OR btrim(p_prompt) = '' OR octet_length(p_prompt) > 32768
                OR jsonb_typeof(p_failed_rules) IS DISTINCT FROM 'array' THEN RETURN; END IF;
            SELECT * INTO g FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call);
            IF NOT FOUND OR g.context_hash IS DISTINCT FROM p_context_hash
                OR g.request_hash IS DISTINCT FROM p_generation_hash
                OR g.provenance_json::jsonb->>'report_id' IS DISTINCT FROM p_report
                OR NOT EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_authorization AND e.agent_job_id = p_job
                        AND e.agent_attempt_number = p_attempt AND e.manager_id = j.trusted_context->>'actor_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome = 'available') THEN RETURN; END IF;

            IF p_review IS NULL AND p_review_call IS NULL AND p_review_hash IS NULL
                AND p_failed_rules <> '[]'::jsonb THEN
                repair_revision := 2;
                semantic_status := 'not-run';
                review_findings := '[]'::jsonb;
            ELSIF p_review IS NOT NULL AND p_review_call IS NOT NULL AND p_review_hash IS NOT NULL
                AND p_failed_rules = '[]'::jsonb THEN
                SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,p_review,p_review_call);
                IF NOT FOUND OR v.request_hash IS DISTINCT FROM p_review_hash OR v.model IS DISTINCT FROM g.model
                    OR v.candidate_hash IS DISTINCT FROM g.candidate_hash
                    OR v.review_payload::jsonb IS DISTINCT FROM v.completion::jsonb
                    OR v.review_payload::jsonb->>'verdict' IS DISTINCT FROM 'needs_correction' THEN RETURN; END IF;
                repair_revision := 3;
                semantic_status := 'reject';
                review_findings := v.review_payload::jsonb->'findings';
            ELSE RETURN; END IF;

            repair_id := p_job || '/validation/correction/1';
            provenance := jsonb_build_object('report_id',p_report,'context_hash',p_context_hash,
                'generation_call_id',p_generation_call,'generation_request_hash',p_generation_hash,
                'review_request_hash',p_review_hash,'model',g.model,
                'correction_revision',repair_revision,'correction_prompt',p_prompt,
                'prompt_version',j.trusted_context->>'prompt_version','contract_version',j.trusted_context->>'contract_version');
            SELECT r.* INTO prior FROM report_analysis.validation_receipts r WHERE r.receipt_id = repair_id;
            IF FOUND THEN
                IF prior.job_id = p_job AND prior.status = 'needs-correction'
                    AND prior.candidate_ref = p_candidate AND prior.candidate_hash = g.candidate_hash
                    AND prior.review_candidate_ref IS NOT DISTINCT FROM p_review
                    AND prior.review_call_id IS NOT DISTINCT FROM p_review_call
                    AND prior.failed_rules = p_failed_rules AND prior.findings = review_findings
                    AND (prior.provenance - 'authorization_receipt') = provenance THEN
                    RETURN QUERY SELECT repair_id,repair_revision,p_candidate,p_prompt;
                END IF;
                RETURN;
            END IF;
            IF EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision >= repair_revision)
                OR EXISTS (SELECT 1 FROM report_analysis.validation_receipts r WHERE r.job_id = p_job AND r.status = 'needs-correction')
                OR j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN RETURN; END IF;
            INSERT INTO report_analysis.validation_receipts(receipt_id,job_id,attempt_number,candidate_ref,
                candidate_hash,input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,
                semantic_reason,review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
            VALUES(repair_id,p_job,p_attempt,p_candidate,g.candidate_hash,j.input_context_ref,'1.0',
                p_review IS NOT NULL,p_failed_rules,semantic_status,'needs-correction',p_review,p_review_call,
                review_findings,provenance || jsonb_build_object('authorization_receipt',p_authorization),
                'needs-correction',j.trace_id);
            RETURN QUERY SELECT repair_id,repair_revision,p_candidate,p_prompt;
        END
        $body$;

        CREATE OR REPLACE FUNCTION report_analysis.accept_initial_analysis(p_job text, p_attempt int, p_token uuid,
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

            SELECT x.*, 1 AS revision, NULL::text AS correction_receipt INTO g
                FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call) x;
            IF NOT FOUND THEN
                SELECT x.job_type,x.input_context_ref,x.input_json,x.context_hash,x.provenance_json,
                    x.candidate_ref,x.candidate_hash,x.candidate_payload,x.call_id,x.request_hash,
                    x.model,x.output_bound,x.completion,x.revision,x.correction_receipt INTO g
                FROM report_analysis.read_correction_binding(p_job,p_attempt,p_token,p_candidate,p_generation_call) x;
            END IF;
            IF NOT FOUND OR g.job_type <> 'AnalyzeSignal' OR g.context_hash IS DISTINCT FROM p_context_hash
                OR g.request_hash IS DISTINCT FROM p_generation_hash
                OR (g.revision = 1 AND EXISTS (SELECT 1 FROM report_analysis.validation_receipts r
                    WHERE r.job_id = p_job AND r.status = 'needs-correction')) THEN RETURN; END IF;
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
                    OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision > g.revision)
                    THEN RETURN;
                END IF;
                semantic_status := 'not-required';
                semantic_reason := 'no-model-authored-claims';
            ELSIF p_review IS NOT NULL AND p_review_call IS NOT NULL AND p_review_hash IS NOT NULL THEN
                SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,p_review,p_review_call);
                IF NOT FOUND OR v.request_hash IS DISTINCT FROM p_review_hash
                    OR v.candidate_hash IS DISTINCT FROM g.candidate_hash
                    OR v.model IS DISTINCT FROM g.model
                    OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision > g.revision + 1)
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
                'review_request_hash',p_review_hash,'correction_receipt_ref',g.correction_receipt,'prompt_version',j.trusted_context->>'prompt_version',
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
        DROP FUNCTION report_analysis.model_input_ref(text,text);
        """);
}
