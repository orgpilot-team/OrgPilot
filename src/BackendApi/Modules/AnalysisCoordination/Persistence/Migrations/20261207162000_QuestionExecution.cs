using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261207162000_QuestionExecution")]
public sealed class QuestionExecution : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE agent_jobs.question_answers (
            job_id text PRIMARY KEY REFERENCES agent_jobs.jobs(job_id),
            attempt_number int NOT NULL,
            candidate_ref text NOT NULL,
            receipt_ref text NOT NULL UNIQUE,
            query_id uuid REFERENCES scoped_evidence.read_receipts(query_id),
            query_hash text,
            payload jsonb NOT NULL CHECK (jsonb_typeof(payload) = 'object'),
            trace_id text NOT NULL,
            accepted_at timestamptz NOT NULL,
            FOREIGN KEY (job_id, attempt_number) REFERENCES agent_jobs.attempts(job_id, attempt_number),
            FOREIGN KEY (job_id, candidate_ref) REFERENCES agent_jobs.candidates(job_id, candidate_ref),
            CHECK ((query_id IS NULL) = (query_hash IS NULL))
        );
        REVOKE ALL ON agent_jobs.question_answers FROM PUBLIC, orgpilot_api, orgpilot_agent_runtime;

        -- The session lock prevents concurrent questions from changing the history window
        -- while a retryable model step is still using its pinned context.
        CREATE FUNCTION agent_jobs.enqueue_question(p_job text,p_type text,p_run text,p_key text,
            p_input text,p_context jsonb,p_deadline timestamptz,p_trace text,p_dependencies jsonb)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE prior agent_jobs.jobs%ROWTYPE;
        BEGIN
            IF p_type IS DISTINCT FROM 'AnswerManagerQuestion'
                OR coalesce(length(p_context->>'conversation_ref'),0) NOT BETWEEN 1 AND 100
                OR coalesce(length(p_context->>'subject_ref'),0) NOT BETWEEN 1 AND 100
                OR coalesce(length(p_context->>'question_text'),0) NOT BETWEEN 1 AND 4000
                OR coalesce(p_context->>'question_mode','') NOT IN ('registered','adhoc','refused','refused-individual')
                OR p_context->>'question_run_id' IS DISTINCT FROM p_run
                OR EXISTS (SELECT 1 FROM unnest(ARRAY['actor_id','scope_id','scope_fingerprint',
                    'organization_version','policy_version','snapshot_id','resource','purpose']) AS k(name)
                    WHERE coalesce(length(p_context->>k.name),0) NOT BETWEEN 1 AND 500) THEN
                RAISE EXCEPTION 'Invalid pinned question context' USING ERRCODE = '22023';
            END IF;
            PERFORM pg_advisory_xact_lock(hashtextextended(jsonb_build_array(
                p_run,p_context->>'actor_id',p_context->>'conversation_ref')::text,0));
            SELECT j.* INTO prior FROM agent_jobs.jobs j
                WHERE j.job_type = p_type AND j.run_id IS NOT DISTINCT FROM p_run
                    AND j.trusted_context->>'actor_id' = p_context->>'actor_id'
                    AND j.trusted_context->>'conversation_ref' = p_context->>'conversation_ref'
                    AND j.trusted_context->>'subject_ref' = p_context->>'subject_ref';
            IF FOUND THEN
                IF prior.job_id IS DISTINCT FROM p_job OR prior.trusted_context IS DISTINCT FROM p_context THEN
                    RAISE EXCEPTION 'Question identity conflict' USING ERRCODE = '22023';
                END IF;
                RETURN agent_jobs.enqueue(p_job,p_type,p_run,p_key,p_input,p_context,
                    prior.deadline_at,p_trace,p_dependencies);
            END IF;
            IF EXISTS (SELECT 1 FROM agent_jobs.jobs j
                WHERE j.job_type = p_type AND j.run_id IS NOT DISTINCT FROM p_run
                    AND j.trusted_context->>'actor_id' = p_context->>'actor_id'
                    AND j.trusted_context->>'conversation_ref' = p_context->>'conversation_ref'
                    AND j.trusted_context->>'scope_fingerprint' = p_context->>'scope_fingerprint'
                    AND j.state IN ('ready','leased')) THEN
                RAISE EXCEPTION 'Conversation already has a pending question' USING ERRCODE = '22023';
            END IF;
            RETURN agent_jobs.enqueue(p_job,p_type,p_run,p_key,p_input,p_context,p_deadline,p_trace,p_dependencies);
        END
        $function$;

        CREATE FUNCTION agent_jobs.read_question_candidate(p_job text,p_attempt int,p_token uuid,p_candidate text)
        RETURNS TABLE (payload_json text, model_completion text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE j agent_jobs.jobs%ROWTYPE;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL OR j.job_type <> 'AnswerManagerQuestion' THEN RETURN; END IF;
            RETURN QUERY SELECT c.payload::text,m.completion FROM agent_jobs.candidates c
                LEFT JOIN agent_jobs.model_calls m ON m.call_id::text = c.payload->>'model_call_id'
                    AND m.job_id = c.job_id AND m.step_key = 'question-route-v1' AND m.state = 'succeeded'
                WHERE c.job_id = j.job_id AND c.candidate_ref = p_candidate AND c.revision = 1
                    AND c.candidate_kind = 'generation' AND c.input_context_ref = j.input_context_ref;
        END
        $function$;

        CREATE FUNCTION agent_jobs.read_accepted_question(p_job text,p_attempt int,p_token uuid,p_candidate text)
        RETURNS TABLE (result_ref text, receipt_ref text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
            SELECT j.result_ref,q.receipt_ref FROM agent_jobs.jobs j
            JOIN agent_jobs.attempts a ON a.job_id = j.job_id AND a.attempt_number = j.attempt_number
            JOIN agent_jobs.question_answers q ON q.job_id = j.job_id
            WHERE j.job_id = p_job AND j.job_type = 'AnswerManagerQuestion' AND j.state = 'succeeded'
                AND a.attempt_number = p_attempt AND a.lease_token = p_token AND a.outcome = 'succeeded'
                AND q.attempt_number = p_attempt AND q.candidate_ref = p_candidate
                AND q.receipt_ref = j.validation_receipt_ref
        $function$;

        -- Backend alone may accept. The conversation write uses the accepted answer
        -- and the sealed question, never a Runtime-supplied assistant message.
        CREATE FUNCTION agent_jobs.accept_question(p_job text,p_attempt int,p_token uuid,p_candidate text,
            p_query uuid,p_answer jsonb)
        RETURNS TABLE (result_ref text,receipt_ref text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            c agent_jobs.candidates%ROWTYPE;
            ctx jsonb;
            answer_status text;
            expected_outcome text;
            query_hash_value text;
            accepted_ref text;
            receipt text;
            next_ordinal bigint;
            accepted_at_value timestamptz;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL THEN
                RETURN QUERY SELECT * FROM agent_jobs.read_accepted_question(p_job,p_attempt,p_token,p_candidate);
                RETURN;
            END IF;
            IF j.job_type <> 'AnswerManagerQuestion' THEN RETURN; END IF;
            ctx := j.trusted_context;
            SELECT x.* INTO c FROM agent_jobs.candidates x WHERE x.job_id = p_job
                AND x.candidate_ref = p_candidate AND x.revision = 1 AND x.candidate_kind = 'generation'
                AND x.input_context_ref = j.input_context_ref;
            IF NOT FOUND THEN RETURN; END IF;
            answer_status := p_answer->>'answer_status';
            IF jsonb_typeof(p_answer) IS DISTINCT FROM 'object'
                OR p_answer->>'question_id' IS DISTINCT FROM ctx->>'subject_ref'
                OR p_answer->>'manager_id' IS DISTINCT FROM ctx->>'actor_id'
                OR coalesce(length(p_answer->>'answer_fa'),0) NOT BETWEEN 1 AND 16000
                OR p_answer ? 'sql'
                OR coalesce(answer_status,'') NOT IN ('answered','data_unavailable','refused_out_of_scope',
                    'refused_individual_data','clarification_requested')
                OR NOT coalesce((ctx->>'question_mode' = 'registered' AND c.payload->>'kind' = 'registered'
                        AND answer_status IN ('answered','data_unavailable'))
                    OR (ctx->>'question_mode' = 'refused' AND c.payload->>'kind' = 'refused'
                        AND answer_status = 'refused_out_of_scope')
                    OR (ctx->>'question_mode' = 'refused-individual' AND c.payload->>'kind' = 'refused-individual'
                        AND answer_status = 'refused_individual_data')
                    OR (ctx->>'question_mode' = 'adhoc' AND c.payload->>'kind' = 'adhoc'
                        AND answer_status IN ('answered','data_unavailable'))
                    OR (ctx->>'question_mode' = 'adhoc' AND c.payload->>'kind' = 'clarification'
                        AND answer_status = 'clarification_requested'),false) THEN
                RAISE EXCEPTION 'Question result is inconsistent with its pinned candidate' USING ERRCODE = '22023';
            END IF;
            IF answer_status = 'answered' THEN
                IF jsonb_typeof(p_answer->'rows') IS DISTINCT FROM 'array' OR p_query IS NULL THEN
                    RAISE EXCEPTION 'Missing question rows or query' USING ERRCODE = '22023';
                END IF;
                IF jsonb_array_length(p_answer->'rows') NOT BETWEEN 1 AND 256 OR EXISTS (
                    SELECT 1 FROM jsonb_array_elements(p_answer->'rows') AS row_data(value)
                    WHERE jsonb_typeof(row_data.value) IS DISTINCT FROM 'object'
                        OR row_data.value->>'query_id' IS DISTINCT FROM p_query::text
                        OR row_data.value ? 'sql') THEN
                    RAISE EXCEPTION 'Question rows do not reference the validated query' USING ERRCODE = '22023';
                END IF;
            ELSIF p_answer ? 'rows' THEN
                RAISE EXCEPTION 'A non-answer cannot contain business rows' USING ERRCODE = '22023';
            END IF;
            expected_outcome := CASE answer_status WHEN 'answered' THEN 'available'
                WHEN 'data_unavailable' THEN 'data_unavailable'
                WHEN 'refused_out_of_scope' THEN 'refused_out_of_scope' END;
            IF expected_outcome IS NOT NULL THEN
                SELECT e.result_hash INTO query_hash_value FROM scoped_evidence.read_receipts e
                WHERE e.query_id = p_query AND e.agent_job_id = p_job AND e.agent_attempt_number = p_attempt
                    AND e.manager_id = ctx->>'actor_id' AND e.snapshot_id = ctx->>'snapshot_id'
                    AND e.organization_version = ctx->>'organization_version'
                    AND e.policy_version = ctx->>'policy_version' AND e.resource = ctx->>'resource'
                    AND e.purpose = ctx->>'purpose' AND e.outcome = expected_outcome
                    AND (e.scope_id = ctx->>'scope_id' OR
                        (expected_outcome = 'refused_out_of_scope' AND e.scope_id = ''))
                    AND (CASE WHEN c.payload->>'kind' = 'adhoc' THEN
                        e.question_id = ctx->>'subject_ref' AND e.validated_sql = c.payload->>'sql'
                        ELSE e.validated_sql IS NULL END);
                IF NOT FOUND THEN
                    RAISE EXCEPTION 'Question has no matching scoped query receipt' USING ERRCODE = '22023';
                END IF;
            ELSIF p_query IS NOT NULL THEN
                RAISE EXCEPTION 'A no-query result cannot claim query evidence' USING ERRCODE = '22023';
            END IF;

            accepted_ref := p_job || '/answer';
            receipt := p_job || '/validation';
            accepted_at_value := clock_timestamp();
            INSERT INTO agent_jobs.question_answers(job_id,attempt_number,candidate_ref,receipt_ref,query_id,
                query_hash,payload,trace_id,accepted_at)
            VALUES(p_job,p_attempt,p_candidate,receipt,p_query,query_hash_value,p_answer,j.trace_id,accepted_at_value);

            INSERT INTO agent_jobs.conversation_sessions(session_id,manager_id,scope_id,scope_fingerprint,
                organization_version,policy_version)
            VALUES(ctx->>'conversation_ref',ctx->>'actor_id',ctx->>'scope_id',ctx->>'scope_fingerprint',
                ctx->>'organization_version',ctx->>'policy_version') ON CONFLICT DO NOTHING;
            PERFORM 1 FROM agent_jobs.conversation_sessions s
                WHERE s.session_id = ctx->>'conversation_ref' AND s.manager_id = ctx->>'actor_id'
                    AND s.scope_id = ctx->>'scope_id' AND s.scope_fingerprint = ctx->>'scope_fingerprint'
                    AND s.organization_version = ctx->>'organization_version'
                    AND s.policy_version = ctx->>'policy_version' FOR UPDATE;
            SELECT coalesce(max(t.ordinal),0)+1 INTO next_ordinal FROM agent_jobs.conversation_turns t
                WHERE t.session_id = ctx->>'conversation_ref' AND t.manager_id = ctx->>'actor_id'
                    AND t.scope_id = ctx->>'scope_id' AND t.scope_fingerprint = ctx->>'scope_fingerprint'
                    AND t.organization_version = ctx->>'organization_version'
                    AND t.policy_version = ctx->>'policy_version';
            INSERT INTO agent_jobs.conversation_turns(session_id,manager_id,scope_id,scope_fingerprint,
                organization_version,policy_version,turn_id,ordinal,validation_receipt_ref,role,content)
            VALUES
                (ctx->>'conversation_ref',ctx->>'actor_id',ctx->>'scope_id',ctx->>'scope_fingerprint',
                    ctx->>'organization_version',ctx->>'policy_version',p_job||'/manager',next_ordinal,
                    receipt,'manager',ctx->>'question_text'),
                (ctx->>'conversation_ref',ctx->>'actor_id',ctx->>'scope_id',ctx->>'scope_fingerprint',
                    ctx->>'organization_version',ctx->>'policy_version',p_job||'/assistant',next_ordinal+1,
                    receipt,'assistant',CASE WHEN length(p_answer::text) <= 16000
                        THEN p_answer::text ELSE p_answer->>'answer_fa' END);
            accepted_at_value := clock_timestamp();
            IF j.lease_until <= accepted_at_value OR j.deadline_at <= accepted_at_value THEN
                RAISE EXCEPTION 'Question lease expired during acceptance' USING ERRCODE = '55000';
            END IF;
            UPDATE agent_jobs.attempts a SET ended_at = accepted_at_value,outcome = 'succeeded'
                WHERE a.job_id = p_job AND a.attempt_number = p_attempt AND a.lease_token = p_token
                    AND a.ended_at IS NULL;
            IF NOT FOUND THEN RAISE EXCEPTION 'Question attempt is not open' USING ERRCODE = '55000'; END IF;
            UPDATE agent_jobs.jobs x SET state = 'succeeded',result_ref = accepted_ref,
                validation_receipt_ref = receipt,lease_until = NULL,lease_token = NULL,finished_at = accepted_at_value
                WHERE x.job_id = p_job;
            RETURN QUERY SELECT accepted_ref,receipt;
        END
        $function$;

        CREATE FUNCTION agent_jobs.read_question_status(p_job text,p_actor text,p_org text,p_policy text)
        RETURNS TABLE (trusted_context jsonb,state text,result_ref text,receipt_ref text,failure_code text,
            payload_json text,trace_id text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
            SELECT j.trusted_context,j.state,j.result_ref,j.validation_receipt_ref,j.failure_code,
                CASE WHEN j.state = 'succeeded' THEN q.payload::text END,j.trace_id
            FROM agent_jobs.jobs j LEFT JOIN agent_jobs.question_answers q ON q.job_id = j.job_id
                AND q.receipt_ref = j.validation_receipt_ref
            WHERE j.job_id = p_job AND j.job_type = 'AnswerManagerQuestion'
                AND j.trusted_context->>'actor_id' = p_actor
                AND j.trusted_context->>'organization_version' = p_org
                AND j.trusted_context->>'policy_version' = p_policy
        $function$;

        REVOKE ALL ON FUNCTION agent_jobs.enqueue_question(text,text,text,text,text,jsonb,timestamptz,text,jsonb),
            agent_jobs.read_question_candidate(text,int,uuid,text),
            agent_jobs.read_accepted_question(text,int,uuid,text),
            agent_jobs.accept_question(text,int,uuid,text,uuid,jsonb),
            agent_jobs.read_question_status(text,text,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION agent_jobs.enqueue_question(text,text,text,text,text,jsonb,timestamptz,text,jsonb),
            agent_jobs.read_question_candidate(text,int,uuid,text),
            agent_jobs.read_accepted_question(text,int,uuid,text),
            agent_jobs.accept_question(text,int,uuid,text,uuid,jsonb),
            agent_jobs.read_question_status(text,text,text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION agent_jobs.read_question_status(text,text,text,text);
        DROP FUNCTION agent_jobs.accept_question(text,int,uuid,text,uuid,jsonb);
        DROP FUNCTION agent_jobs.read_accepted_question(text,int,uuid,text);
        DROP FUNCTION agent_jobs.read_question_candidate(text,int,uuid,text);
        DROP FUNCTION agent_jobs.enqueue_question(text,text,text,text,text,jsonb,timestamptz,text,jsonb);
        DROP TABLE agent_jobs.question_answers;
        """);
}
