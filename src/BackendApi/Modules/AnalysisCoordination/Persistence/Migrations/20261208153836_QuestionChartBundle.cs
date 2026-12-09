using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations
{
    /// <inheritdoc />
    public partial class QuestionChartBundle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "chart_bundle_hash",
                schema: "agent_jobs",
                table: "question_answers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "chart_bundle_json",
                schema: "agent_jobs",
                table: "question_answers",
                type: "text",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "question_answers_chart_bundle_check",
                schema: "agent_jobs",
                table: "question_answers",
                sql: "(chart_bundle_json IS NULL AND chart_bundle_hash IS NULL) OR (chart_bundle_json IS NOT NULL AND chart_bundle_hash IS NOT NULL AND jsonb_typeof(chart_bundle_json::jsonb) = 'object' AND chart_bundle_hash ~ '^[0-9a-f]{64}$')");
            // PostgreSQL-specific fenced acceptance and scoped projection functions.
            // Preserve the prior signatures for existing accepted answers and rolling upgrades.
            migrationBuilder.Sql("""
            CREATE FUNCTION agent_jobs.question_chart_matches(p_job text,p_query uuid,p_answer jsonb,p_context jsonb,
                p_chart_json text,p_chart_hash text)
            RETURNS boolean LANGUAGE plpgsql IMMUTABLE SET search_path = pg_catalog
            AS $body$
            DECLARE
                bundle jsonb;
                chart jsonb;
                points jsonb;
                intent jsonb;
                expected_id text;
            BEGIN
                IF p_chart_json IS NULL OR p_chart_hash IS NULL
                    OR encode(sha256(convert_to(p_chart_json,'UTF8')),'hex') IS DISTINCT FROM p_chart_hash
                THEN RETURN false; END IF;
                bundle := p_chart_json::jsonb;
                intent := p_context->'question_chart_intent';
                expected_id := 'answer-chart/' || (intent->>'measure_ref');
                IF jsonb_typeof(bundle) IS DISTINCT FROM 'object'
                    OR jsonb_typeof(intent) IS DISTINCT FROM 'object'
                    OR jsonb_typeof(p_context->'question_chart_policy') IS DISTINCT FROM 'object'
                    OR bundle->'policy' IS DISTINCT FROM p_context->'question_chart_policy'
                    OR jsonb_typeof(bundle->'charts') IS DISTINCT FROM 'array'
                    OR jsonb_typeof(bundle->'unavailable_charts') IS DISTINCT FROM 'array'
                THEN RETURN false; END IF;
                IF jsonb_array_length(bundle->'charts') = 0 THEN
                    RETURN jsonb_array_length(bundle->'unavailable_charts') = 1
                        AND bundle->'unavailable_charts'->0->>'chart_id' = expected_id;
                END IF;
                IF jsonb_array_length(bundle->'charts') <> 1
                    OR jsonb_array_length(bundle->'unavailable_charts') <> 0
                    OR p_query IS NULL OR p_answer->>'answer_status' IS DISTINCT FROM 'answered'
                    OR jsonb_typeof(p_answer->'rows') IS DISTINCT FROM 'array'
                THEN RETURN false; END IF;
                chart := bundle->'charts'->0;
                IF chart->>'chart_id' IS DISTINCT FROM expected_id
                    OR chart->>'source_kind' IS DISTINCT FROM 'answer'
                    OR chart->>'source_id' IS DISTINCT FROM p_context->>'subject_ref'
                    OR chart->>'source_version' IS DISTINCT FROM (p_job || '/answer')
                    OR chart->>'scope_ref' IS DISTINCT FROM p_context->>'scope_id'
                    OR chart->>'snapshot_id' IS DISTINCT FROM p_context->>'snapshot_id'
                    OR chart->>'measure_ref' IS DISTINCT FROM intent->>'measure_ref'
                    OR chart->>'type' IS DISTINCT FROM intent->>'type'
                    OR coalesce(chart->>'type','') NOT IN ('line','bar')
                    OR chart->'target_line' IS DISTINCT FROM 'null'::jsonb
                    OR jsonb_typeof(chart->'series') IS DISTINCT FROM 'array'
                THEN RETURN false; END IF;
                IF jsonb_array_length(chart->'series') <> 1 THEN RETURN false; END IF;
                points := chart->'series'->0->'points';
                IF jsonb_typeof(points) IS DISTINCT FROM 'array' THEN RETURN false; END IF;
                IF jsonb_array_length(points) NOT BETWEEN 2 AND 256
                    OR jsonb_array_length(points) <> jsonb_array_length(p_answer->'rows')
                    OR EXISTS (SELECT 1 FROM jsonb_array_elements(points) pt(value)
                        WHERE coalesce(jsonb_typeof(pt.value->'value'),'') NOT IN ('string','null')
                            OR pt.value#>>'{lineage,query_id}' IS DISTINCT FROM p_query::text
                            OR pt.value#>>'{lineage,scope_ref}' IS DISTINCT FROM p_context->>'scope_id'
                            OR pt.value#>>'{lineage,snapshot_id}' IS DISTINCT FROM p_context->>'snapshot_id'
                            OR pt.value#>>'{lineage,source_version}' IS DISTINCT FROM (p_job||'/answer')
                            OR pt.value#>>'{lineage,measure_ref}' IS DISTINCT FROM intent->>'measure_ref')
                    OR EXISTS (SELECT 1 FROM jsonb_array_elements(p_answer->'rows') r(value)
                        WHERE r.value->>'measure' IS DISTINCT FROM intent->>'measure_ref'
                            OR r.value->>'query_id' IS DISTINCT FROM p_query::text
                            OR r.value->>'source_query_id' IS NULL
                            OR coalesce(jsonb_typeof(r.value->'value'),'') NOT IN ('number','null')
                            OR (r.value ? 'scope_id' AND r.value->>'scope_id' IS DISTINCT FROM p_context->>'scope_id'))
                THEN RETURN false; END IF;
                RETURN NOT EXISTS (
                    WITH expected AS (
                        SELECT jsonb_build_object('category_id',
                            CASE WHEN chart->>'type'='line' THEN r.value->>'period' ELSE r.value->>'dimension_value' END,
                            'value',r.value->'value','source',r.value->>'source_query_id') AS point
                        FROM jsonb_array_elements(p_answer->'rows') r(value)
                    ), supplied AS (
                        SELECT jsonb_build_object('category_id',pt.value->>'category_id',
                            'value',(pt.value->>'value')::numeric,'source',pt.value#>>'{lineage,evidence_ref}') AS point
                        FROM jsonb_array_elements(points) pt(value)
                    )
                    (SELECT point FROM expected EXCEPT ALL SELECT point FROM supplied)
                    UNION ALL
                    (SELECT point FROM supplied EXCEPT ALL SELECT point FROM expected)
                );
            EXCEPTION WHEN data_exception THEN
                RETURN false;
            END
            $body$;
            REVOKE ALL ON FUNCTION agent_jobs.question_chart_matches(text,uuid,jsonb,jsonb,text,text) FROM PUBLIC,
                orgpilot_api,orgpilot_agent_runtime;

            CREATE FUNCTION agent_jobs.accept_question(p_job text,p_attempt int,p_token uuid,p_candidate text,
                p_query uuid,p_answer jsonb,p_chart_json text,p_chart_hash text)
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
                -- Keep the formal answer independent of an invalid optional chart. The accepted
                -- projection is inserted once under the same current attempt and receipt.
                IF agent_jobs.question_chart_matches(p_job,p_query,p_answer,ctx,p_chart_json,p_chart_hash) IS NOT TRUE THEN
                    p_chart_json := NULL; p_chart_hash := NULL;
                END IF;
                INSERT INTO agent_jobs.question_answers(job_id,attempt_number,candidate_ref,receipt_ref,query_id,
                    query_hash,payload,trace_id,accepted_at,chart_bundle_json,chart_bundle_hash)
                VALUES(p_job,p_attempt,p_candidate,receipt,p_query,query_hash_value,p_answer,j.trace_id,accepted_at_value,
                    p_chart_json,p_chart_hash);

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

            CREATE FUNCTION agent_jobs.read_question_status_with_chart(p_job text,p_actor text,p_org text,p_policy text)
            RETURNS TABLE (trusted_context jsonb,state text,result_ref text,receipt_ref text,failure_code text,
                payload_json text,trace_id text,chart_bundle_json text)
            LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp
            AS $function$
                SELECT s.trusted_context,s.state,s.result_ref,s.receipt_ref,s.failure_code,s.payload_json,s.trace_id,
                    CASE WHEN s.state='succeeded' AND agent_jobs.question_chart_matches(p_job,q.query_id,q.payload,
                        s.trusted_context,q.chart_bundle_json,q.chart_bundle_hash)
                    THEN q.chart_bundle_json END
                FROM agent_jobs.read_question_status(p_job,p_actor,p_org,p_policy) s
                LEFT JOIN agent_jobs.question_answers q ON q.job_id=p_job AND q.receipt_ref=s.receipt_ref
            $function$;
            REVOKE ALL ON FUNCTION agent_jobs.accept_question(text,int,uuid,text,uuid,jsonb,text,text),
                agent_jobs.read_question_status_with_chart(text,text,text,text) FROM PUBLIC;
            GRANT EXECUTE ON FUNCTION agent_jobs.accept_question(text,int,uuid,text,uuid,jsonb,text,text),
                agent_jobs.read_question_status_with_chart(text,text,text,text) TO orgpilot_api;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP FUNCTION agent_jobs.read_question_status_with_chart(text,text,text,text);
                DROP FUNCTION agent_jobs.accept_question(text,int,uuid,text,uuid,jsonb,text,text);
                DROP FUNCTION agent_jobs.question_chart_matches(text,uuid,jsonb,jsonb,text,text);
                """);

            migrationBuilder.DropCheckConstraint(
                name: "question_answers_chart_bundle_check",
                schema: "agent_jobs",
                table: "question_answers");

            migrationBuilder.DropColumn(
                name: "chart_bundle_hash",
                schema: "agent_jobs",
                table: "question_answers");

            migrationBuilder.DropColumn(
                name: "chart_bundle_json",
                schema: "agent_jobs",
                table: "question_answers");
        }
    }
}
