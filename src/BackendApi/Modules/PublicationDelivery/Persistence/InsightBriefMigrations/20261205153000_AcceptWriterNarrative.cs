using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery.InsightBriefMigrations;

[DbContext(typeof(InsightBriefDbContext))]
[Migration("20261205153000_AcceptWriterNarrative")]
public sealed class AcceptWriterNarrative : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE report_analysis.writer_outputs (
            job_id text PRIMARY KEY REFERENCES agent_jobs.jobs(job_id),
            result_ref text NOT NULL UNIQUE,
            report_id text NOT NULL,
            validation_receipt_ref text NOT NULL UNIQUE,
            narrative jsonb NOT NULL CHECK (jsonb_typeof(narrative) = 'object'),
            accepted_at timestamptz NOT NULL,
            FOREIGN KEY (job_id,validation_receipt_ref) REFERENCES report_analysis.validation_receipts(job_id,receipt_id)
        );
        REVOKE ALL ON report_analysis.writer_outputs FROM PUBLIC;

        CREATE FUNCTION report_analysis.writer_authorized(j agent_jobs.jobs,p_attempt int,p_receipt uuid)
        RETURNS boolean LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp
        AS $body$
            SELECT j.job_id IS NOT NULL AND j.job_type = 'WriteManagerReport'
                AND j.trusted_context->>'contract_version' = '1.0'
                AND j.trusted_context->>'prompt_version' = 'report-v1'
                AND j.trusted_context->'evidence_refs' = jsonb_build_array(j.trusted_context->>'subject_ref')
                AND EXISTS (
                    SELECT 1 FROM scoped_evidence.read_receipts e
                    WHERE e.query_id = p_receipt AND e.agent_job_id = j.job_id AND e.agent_attempt_number = p_attempt
                        AND e.manager_id = j.trusted_context->>'actor_id' AND e.scope_id = j.trusted_context->>'scope_id'
                        AND e.snapshot_id = j.trusted_context->>'snapshot_id'
                        AND e.organization_version = j.trusted_context->>'organization_version'
                        AND e.policy_version = j.trusted_context->>'policy_version'
                        AND e.resource = 'report-package' AND e.purpose = 'monitor-performance'
                        AND e.outcome IN ('available','data_unavailable')
                )
        $body$;

        CREATE FUNCTION report_analysis.writer_insights(j agent_jobs.jobs)
        RETURNS TABLE (block_id text,episode_id text,output_json text)
        LANGUAGE sql STABLE SET search_path = pg_catalog, pg_temp
        AS $body$
                SELECT b.id, brief.episode_id, b.analysis_output::text
                FROM agent_jobs.dependencies d
                JOIN agent_jobs.jobs a ON a.job_id = d.prerequisite_job_id
                JOIN report_analysis.analysis_blocks b ON b.agent_job_ref = a.job_id AND b.id = a.result_ref
                JOIN report_analysis.insight_briefs brief ON brief.id = b.insight_brief_id
                JOIN report_analysis.input_contexts i ON i.context_ref = b.input_context_ref AND i.job_id = a.job_id
                JOIN report_analysis.validation_receipts v ON v.receipt_id = b.validation_receipt_ref
                    AND v.job_id = a.job_id AND a.validation_receipt_ref = v.receipt_id
                WHERE d.job_id = j.job_id AND d.kind = 'requires_completion'
                    AND a.run_id IS NOT DISTINCT FROM j.run_id AND a.state = 'succeeded' AND a.job_type = 'AnalyzeSignal'
                    AND v.status = 'accepted' AND i.provenance->>'report_id' = j.trusted_context->>'subject_ref'
                    AND (a.trusted_context - 'subject_ref') = (j.trusted_context - 'subject_ref')
                    AND b.scope_fingerprint = j.trusted_context->>'scope_fingerprint'
                    AND b.policy_version = j.trusted_context->>'policy_version'
                    AND b.contract_version = j.trusted_context->>'contract_version'
                ORDER BY brief.episode_id,b.id
        $body$;

        CREATE FUNCTION report_analysis.read_writer_insights(p_job text,p_attempt int,p_token uuid,p_receipt uuid)
        RETURNS TABLE (block_id text,episode_id text,output_json text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF NOT coalesce(report_analysis.writer_authorized(j,p_attempt,p_receipt),false)
                OR j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN RETURN; END IF;
            RETURN QUERY SELECT * FROM report_analysis.writer_insights(j);
        END
        $body$;

        CREATE FUNCTION report_analysis.store_writer_input(p_job text,p_attempt int,p_token uuid,p_receipt uuid,p_input jsonb)
        RETURNS TABLE (input_json text,context_hash text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            provenance_json jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF NOT coalesce(report_analysis.writer_authorized(j,p_attempt,p_receipt),false)
                OR jsonb_typeof(p_input) IS DISTINCT FROM 'object'
                OR p_input->>'schema_version' IS DISTINCT FROM '1.0'
                OR p_input#>>'{manager_context,manager_id}' IS DISTINCT FROM j.trusted_context->>'actor_id'
                OR j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp()
            THEN RETURN; END IF;
            provenance_json := jsonb_build_object('report_id',j.trusted_context->>'subject_ref',
                'scope_fingerprint',j.trusted_context->>'scope_fingerprint','policy_version',j.trusted_context->>'policy_version');
            INSERT INTO report_analysis.input_contexts(context_ref,job_id,revision,input_json,provenance,context_hash)
            VALUES (j.input_context_ref,p_job,1,p_input,provenance_json,
                encode(sha256(convert_to(p_input::text,'UTF8')),'hex'))
            ON CONFLICT (context_ref) DO NOTHING;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Writer lease expired during input admission' USING ERRCODE = '55000';
            END IF;
            RETURN QUERY SELECT i.input_json::text,i.context_hash FROM report_analysis.input_contexts i
                WHERE i.context_ref = j.input_context_ref AND i.job_id = p_job
                    AND i.input_json = p_input AND i.provenance = provenance_json
                    AND j.lease_until > clock_timestamp() AND j.deadline_at > clock_timestamp();
        END
        $body$;

        CREATE FUNCTION report_analysis.accept_writer(p_job text,p_attempt int,p_token uuid,p_receipt uuid,
            p_candidate text,p_generation uuid,p_generation_hash text,p_review text,p_review_call uuid,
            p_review_hash text,p_context_hash text)
        RETURNS TABLE (result_ref text,receipt_ref text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            g record;
            v record;
            result_id text := p_job || '/writer-output';
            validation_id text := p_job || '/validation/writer';
            generation_revision int := 1;
            settled_at timestamptz;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF NOT coalesce(report_analysis.writer_authorized(j,p_attempt,p_receipt),false) THEN RETURN; END IF;
            SELECT * INTO g FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation);
            IF NOT FOUND THEN
                SELECT * INTO g FROM report_analysis.read_writer_correction(p_job,p_attempt,p_token,p_candidate,p_generation);
                IF NOT FOUND THEN RETURN; END IF;
                generation_revision := g.revision;
            END IF;
            IF g.job_type <> 'WriteManagerReport'
                OR g.request_hash IS DISTINCT FROM p_generation_hash OR g.context_hash IS DISTINCT FROM p_context_hash
                OR g.candidate_payload::jsonb IS DISTINCT FROM g.completion::jsonb THEN RETURN; END IF;
            SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,p_review,p_review_call);
            IF NOT FOUND OR v.job_type <> 'WriteManagerReport' OR v.request_hash IS DISTINCT FROM p_review_hash
                OR v.candidate_hash IS DISTINCT FROM g.candidate_hash OR v.model IS DISTINCT FROM g.model
                OR v.revision IS DISTINCT FROM generation_revision
                OR v.review_payload::jsonb IS DISTINCT FROM v.completion::jsonb
                OR (v.completion::jsonb)->>'verdict' IS DISTINCT FROM 'pass'
                OR (v.completion::jsonb)->'findings' IS DISTINCT FROM '[]'::jsonb
                OR EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job
                    AND c.revision > generation_revision + 1)
                OR (generation_revision = 1 AND EXISTS (SELECT 1 FROM report_analysis.validation_receipts r
                    WHERE r.job_id = p_job AND r.status = 'needs-correction'))
            THEN RETURN; END IF;

            settled_at := clock_timestamp();
            IF j.lease_until <= settled_at OR j.deadline_at <= settled_at THEN RETURN; END IF;
            INSERT INTO report_analysis.validation_receipts (receipt_id,job_id,attempt_number,candidate_ref,candidate_hash,
                input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,
                review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
            VALUES (validation_id,p_job,p_attempt,p_candidate,g.candidate_hash,j.input_context_ref,'1.0',true,'[]','pass',
                p_review,p_review_call,'[]',jsonb_build_object('report_id',j.trusted_context->>'subject_ref',
                    'context_hash',p_context_hash,'authorization_receipt',p_receipt,
                    'generation_call_id',p_generation,'generation_request_hash',p_generation_hash,
                    'review_request_hash',p_review_hash),'accepted',j.trace_id);
            INSERT INTO report_analysis.writer_outputs (job_id,result_ref,report_id,validation_receipt_ref,narrative,accepted_at)
            VALUES (p_job,result_id,j.trusted_context->>'subject_ref',validation_id,g.candidate_payload::jsonb,settled_at);
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Writer lease expired during acceptance' USING ERRCODE = '55000';
            END IF;
            UPDATE agent_jobs.attempts a SET ended_at = settled_at,outcome = 'succeeded'
                WHERE a.job_id = p_job AND a.attempt_number = p_attempt AND a.lease_token = p_token AND a.ended_at IS NULL;
            IF NOT FOUND THEN RAISE EXCEPTION 'Writer attempt is no longer open'; END IF;
            UPDATE agent_jobs.jobs x SET state = 'succeeded',result_ref = result_id,validation_receipt_ref = validation_id,
                lease_until = NULL,lease_token = NULL,finished_at = settled_at WHERE x.job_id = p_job;
            RETURN QUERY SELECT result_id,validation_id;
        END
        $body$;

        CREATE FUNCTION report_analysis.prepare_writer_correction(p_job text,p_attempt int,p_token uuid,
            p_receipt uuid,p_candidate text,p_generation uuid,p_generation_hash text,p_review text,p_review_call uuid,
            p_review_hash text,p_context_hash text,p_failed_rules jsonb,p_prompt text)
        RETURNS TABLE(receipt_ref text,revision int,predecessor_ref text,prompt text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $body$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            g record;
            v record;
            repair_revision int := 2;
            repair_id text := p_job || '/validation/correction/1';
            review_status text := 'not-run';
            review_findings jsonb := '[]'::jsonb;
            provenance_json jsonb;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF NOT coalesce(report_analysis.writer_authorized(j,p_attempt,p_receipt),false)
                OR p_prompt IS NULL OR btrim(p_prompt) = '' OR octet_length(p_prompt) > 32768
                OR jsonb_typeof(p_failed_rules) IS DISTINCT FROM 'array' THEN RETURN; END IF;
            SELECT * INTO g FROM report_analysis.read_generation_binding(p_job,p_attempt,p_token,p_candidate,p_generation);
            IF NOT FOUND OR g.request_hash IS DISTINCT FROM p_generation_hash
                OR g.context_hash IS DISTINCT FROM p_context_hash
                OR g.candidate_payload::jsonb IS DISTINCT FROM g.completion::jsonb THEN RETURN; END IF;

            IF p_review IS NOT NULL AND p_review_call IS NOT NULL AND p_review_hash IS NOT NULL AND p_failed_rules = '[]' THEN
                SELECT * INTO v FROM report_analysis.read_review_binding(p_job,p_attempt,p_token,p_candidate,p_review,p_review_call);
                IF NOT FOUND OR v.request_hash IS DISTINCT FROM p_review_hash OR v.model IS DISTINCT FROM g.model
                    OR v.candidate_hash IS DISTINCT FROM g.candidate_hash
                    OR v.review_payload::jsonb IS DISTINCT FROM v.completion::jsonb
                    OR v.review_payload::jsonb->>'verdict' IS DISTINCT FROM 'needs_correction'
                THEN RETURN; END IF;
                repair_revision := 3;
                review_status := 'reject';
                review_findings := v.review_payload::jsonb->'findings';
            ELSIF p_review IS NOT NULL OR p_review_call IS NOT NULL OR p_review_hash IS NOT NULL OR p_failed_rules = '[]'
            THEN RETURN; END IF;

            provenance_json := jsonb_build_object('report_id',j.trusted_context->>'subject_ref',
                'context_hash',p_context_hash,'generation_call_id',p_generation,'generation_request_hash',p_generation_hash,
                'review_request_hash',p_review_hash,'model',g.model,'correction_prompt',p_prompt,
                'correction_revision',repair_revision);
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN RETURN; END IF;
            IF NOT EXISTS (SELECT 1 FROM agent_jobs.candidates c WHERE c.job_id = p_job AND c.revision >= repair_revision)
            THEN
                INSERT INTO report_analysis.validation_receipts(receipt_id,job_id,attempt_number,candidate_ref,
                    candidate_hash,input_context_ref,validator_version,deterministic_pass,failed_rules,semantic_status,
                    semantic_reason,review_candidate_ref,review_call_id,findings,provenance,status,trace_id)
                VALUES(repair_id,p_job,p_attempt,p_candidate,g.candidate_hash,j.input_context_ref,'1.0',
                    p_review IS NOT NULL,p_failed_rules,review_status,'needs-correction',p_review,p_review_call,
                    review_findings,provenance_json || jsonb_build_object('authorization_receipt',p_receipt),
                    'needs-correction',j.trace_id)
                ON CONFLICT (receipt_id) DO NOTHING;
            END IF;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Writer lease expired during correction admission' USING ERRCODE = '55000';
            END IF;
            RETURN QUERY SELECT repair_id,repair_revision,p_candidate,p_prompt
                WHERE EXISTS (SELECT 1 FROM report_analysis.validation_receipts r
                    WHERE r.receipt_id = repair_id AND r.job_id = p_job AND r.candidate_ref = p_candidate
                        AND r.status = 'needs-correction' AND r.candidate_hash = g.candidate_hash
                        AND r.review_candidate_ref IS NOT DISTINCT FROM p_review
                        AND r.review_call_id IS NOT DISTINCT FROM p_review_call
                        AND r.failed_rules = p_failed_rules AND r.findings = review_findings
                        AND r.provenance - 'authorization_receipt' = provenance_json);
        END
        $body$;

        REVOKE ALL ON FUNCTION report_analysis.writer_authorized(agent_jobs.jobs,int,uuid),
            report_analysis.writer_insights(agent_jobs.jobs),
            report_analysis.read_writer_insights(text,int,uuid,uuid),
            report_analysis.store_writer_input(text,int,uuid,uuid,jsonb),
            report_analysis.accept_writer(text,int,uuid,uuid,text,uuid,text,text,uuid,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.read_writer_insights(text,int,uuid,uuid),
            report_analysis.store_writer_input(text,int,uuid,uuid,jsonb),
            report_analysis.accept_writer(text,int,uuid,uuid,text,uuid,text,text,uuid,text,text) TO orgpilot_api;
        REVOKE ALL ON FUNCTION report_analysis.prepare_writer_correction(text,int,uuid,uuid,text,uuid,text,text,uuid,text,text,jsonb,text)
            FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION report_analysis.prepare_writer_correction(text,int,uuid,uuid,text,uuid,text,text,uuid,text,text,jsonb,text)
            TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION report_analysis.prepare_writer_correction(text,int,uuid,uuid,text,uuid,text,text,uuid,text,text,jsonb,text);
        DROP FUNCTION report_analysis.accept_writer(text,int,uuid,uuid,text,uuid,text,text,uuid,text,text);
        DROP FUNCTION report_analysis.store_writer_input(text,int,uuid,uuid,jsonb);
        DROP FUNCTION report_analysis.read_writer_insights(text,int,uuid,uuid);
        DROP FUNCTION report_analysis.writer_insights(agent_jobs.jobs);
        DROP FUNCTION report_analysis.writer_authorized(agent_jobs.jobs,int,uuid);
        DROP TABLE report_analysis.writer_outputs;
        """);
}
