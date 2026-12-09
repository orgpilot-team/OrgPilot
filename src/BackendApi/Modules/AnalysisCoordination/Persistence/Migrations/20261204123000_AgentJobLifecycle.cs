using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261204123000_AgentJobLifecycle")]
public sealed class AgentJobLifecycle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Fixed evaluation profile from ADR-0019. Acceptance compares this projection with DurableJobPolicy.
        CREATE FUNCTION agent_jobs.lifecycle_policy()
        RETURNS TABLE (day_seconds int, lease_seconds int, heartbeat_seconds int,
            poll_seconds int, retry_seconds int, maximum_attempts int)
        LANGUAGE sql IMMUTABLE SET search_path = pg_catalog
        AS $function$ SELECT 300, 30, 10, 2, 2, 2 $function$;

        -- Only Backend may create work. A sealed prerequisite must already exist, making cycles
        -- impossible through this operation. The caller can commit several jobs in topological order.
        CREATE FUNCTION agent_jobs.enqueue(
            p_job_id text, p_job_type text, p_run_id text, p_logical_key text,
            p_input_context_ref text, p_trusted_context jsonb, p_deadline_at timestamptz,
            p_trace_id text, p_dependencies jsonb)
        RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            existing agent_jobs.jobs%ROWTYPE;
            created_id text;
            effective_deadline timestamptz;
            run_deadline timestamptz;
            expected_dependencies jsonb;
            actual_dependencies jsonb;
        BEGIN
            IF p_deadline_at IS NULL OR NOT isfinite(p_deadline_at)
                OR jsonb_typeof(p_trusted_context) IS DISTINCT FROM 'object'
                OR p_trusted_context = '{}'::jsonb
                OR jsonb_typeof(p_dependencies) IS DISTINCT FROM 'array' THEN
                RAISE EXCEPTION 'Invalid pinned agent job plan' USING ERRCODE = '22023';
            END IF;
            IF EXISTS (
                SELECT 1 FROM jsonb_array_elements(p_dependencies) AS d(value)
                WHERE jsonb_typeof(d.value) IS DISTINCT FROM 'object'
                    OR jsonb_typeof(d.value->'job_id') IS DISTINCT FROM 'string'
                    OR jsonb_typeof(d.value->'kind') IS DISTINCT FROM 'string'
                    OR btrim(d.value->>'job_id') = ''
                    OR d.value->>'kind' NOT IN ('requires_success', 'requires_completion')
                    OR d.value - 'job_id' - 'kind' <> '{}'::jsonb
            ) OR EXISTS (
                SELECT 1 FROM jsonb_array_elements(p_dependencies) AS d(value)
                GROUP BY d.value->>'job_id' HAVING count(*) > 1
            ) THEN
                RAISE EXCEPTION 'Invalid or duplicate agent dependency' USING ERRCODE = '22023';
            END IF;

            effective_deadline := p_deadline_at;
            IF p_run_id IS NOT NULL THEN
                SELECT r.due_at INTO run_deadline FROM run_control.runs r WHERE r.id = p_run_id;
                IF NOT FOUND THEN
                    RAISE EXCEPTION 'Missing pinned run' USING ERRCODE = '22023';
                END IF;
                effective_deadline := least(effective_deadline, run_deadline);
            END IF;

            SELECT coalesce(jsonb_agg(d.value ORDER BY d.value->>'job_id'), '[]'::jsonb)
                INTO expected_dependencies FROM jsonb_array_elements(p_dependencies) AS d(value);

            -- INSERT serializes concurrent duplicate logical keys without overwriting existing work.
            INSERT INTO agent_jobs.jobs (job_id, job_type, run_id, logical_key, input_context_ref,
                trusted_context, deadline_at, trace_id)
            VALUES (p_job_id, p_job_type, p_run_id, p_logical_key, p_input_context_ref,
                p_trusted_context, effective_deadline, p_trace_id)
            ON CONFLICT (logical_key) DO NOTHING RETURNING job_id INTO created_id;

            IF created_id IS NULL THEN
                SELECT j.* INTO STRICT existing FROM agent_jobs.jobs j WHERE j.logical_key = p_logical_key;
                SELECT coalesce(jsonb_agg(jsonb_build_object('job_id', d.prerequisite_job_id,
                    'kind', d.kind) ORDER BY d.prerequisite_job_id), '[]'::jsonb)
                    INTO actual_dependencies FROM agent_jobs.dependencies d WHERE d.job_id = existing.job_id;
                IF existing.plan_sealed_at IS NULL
                    OR existing.job_type IS DISTINCT FROM p_job_type
                    OR existing.run_id IS DISTINCT FROM p_run_id
                    OR existing.input_context_ref IS DISTINCT FROM p_input_context_ref
                    OR existing.trusted_context IS DISTINCT FROM p_trusted_context
                    OR existing.deadline_at IS DISTINCT FROM effective_deadline
                    OR actual_dependencies IS DISTINCT FROM expected_dependencies THEN
                    RAISE EXCEPTION 'Agent logical key conflicts with its committed plan'
                        USING ERRCODE = '22023';
                END IF;
                RETURN existing.job_id;
            END IF;

            IF effective_deadline <= clock_timestamp() OR EXISTS (
                SELECT 1 FROM jsonb_array_elements(p_dependencies) AS d(value)
                LEFT JOIN agent_jobs.jobs p ON p.job_id = d.value->>'job_id'
                WHERE p.job_id IS NULL OR p.job_id = created_id OR p.plan_sealed_at IS NULL
            ) THEN
                RAISE EXCEPTION 'Expired plan or missing sealed prerequisite' USING ERRCODE = '22023';
            END IF;

            INSERT INTO agent_jobs.dependencies (job_id, prerequisite_job_id, kind)
                SELECT created_id, d.value->>'job_id', d.value->>'kind'
                FROM jsonb_array_elements(p_dependencies) AS d(value);
            UPDATE agent_jobs.jobs j SET plan_sealed_at = clock_timestamp() WHERE j.job_id = created_id;
            RETURN created_id;
        END
        $function$;

        -- Return only the claimed job's trusted references, not business rows or other jobs.
        CREATE FUNCTION agent_jobs.claim(p_job_types text[])
        RETURNS TABLE (job_id text, job_type text, run_id text, input_context_ref text,
            trusted_context jsonb, deadline_at timestamptz, lease_until timestamptz,
            attempt_number int, lease_token uuid, trace_id text)
        LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            selected agent_jobs.jobs%ROWTYPE;
            policy record;
            now_at timestamptz;
            token uuid;
        BEGIN
            SELECT * INTO policy FROM agent_jobs.lifecycle_policy();
            SELECT j.* INTO selected FROM agent_jobs.jobs j
            WHERE j.state = 'ready' AND j.plan_sealed_at IS NOT NULL
                AND j.job_type = ANY(p_job_types)
                AND j.available_at <= clock_timestamp() AND j.deadline_at > clock_timestamp()
                AND j.attempt_number < policy.maximum_attempts
                AND NOT EXISTS (
                    SELECT 1 FROM agent_jobs.dependencies d
                    JOIN agent_jobs.jobs p ON p.job_id = d.prerequisite_job_id
                    WHERE d.job_id = j.job_id AND (
                        (d.kind = 'requires_success' AND p.state <> 'succeeded')
                        OR (d.kind = 'requires_completion' AND p.state NOT IN ('succeeded', 'failed', 'blocked'))
                    )
                )
            ORDER BY j.available_at, j.deadline_at, j.job_id
            LIMIT 1 FOR UPDATE OF j SKIP LOCKED;

            IF NOT FOUND THEN RETURN; END IF;
            now_at := clock_timestamp();
            IF selected.deadline_at <= now_at THEN RETURN; END IF;
            token := gen_random_uuid();

            INSERT INTO agent_jobs.attempts (job_id, attempt_number, lease_token, started_at, trace_id)
                VALUES (selected.job_id, selected.attempt_number + 1, token, now_at, selected.trace_id);
            UPDATE agent_jobs.jobs j
                SET state = 'leased', attempt_number = selected.attempt_number + 1, lease_token = token,
                    lease_until = least(selected.deadline_at, now_at + make_interval(secs => policy.lease_seconds))
                WHERE j.job_id = selected.job_id RETURNING j.* INTO selected;

            RETURN QUERY SELECT selected.job_id, selected.job_type, selected.run_id,
                selected.input_context_ref, selected.trusted_context, selected.deadline_at,
                selected.lease_until, selected.attempt_number, selected.lease_token, selected.trace_id;
        END
        $function$;

        -- Keep this lock/check helper private. Check the clock after acquiring the job lock.
        CREATE FUNCTION agent_jobs.current_attempt(p_job_id text, p_attempt int, p_token uuid)
        RETURNS agent_jobs.jobs LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            selected agent_jobs.jobs%ROWTYPE;
            now_at timestamptz;
        BEGIN
            SELECT j.* INTO selected FROM agent_jobs.jobs j WHERE j.job_id = p_job_id FOR UPDATE;
            now_at := clock_timestamp();
            IF NOT FOUND OR selected.state <> 'leased' OR selected.attempt_number IS DISTINCT FROM p_attempt
                OR selected.lease_token IS DISTINCT FROM p_token OR selected.lease_until <= now_at
                OR selected.deadline_at <= now_at THEN
                RETURN NULL;
            END IF;
            RETURN selected;
        END
        $function$;

        CREATE FUNCTION agent_jobs.renew(p_job_id text, p_attempt int, p_token uuid)
        RETURNS timestamptz LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            selected agent_jobs.jobs%ROWTYPE;
            policy record;
            renewed_until timestamptz;
            now_at timestamptz;
        BEGIN
            selected := agent_jobs.current_attempt(p_job_id, p_attempt, p_token);
            IF selected.job_id IS NULL THEN RETURN NULL; END IF;
            SELECT * INTO policy FROM agent_jobs.lifecycle_policy();
            now_at := clock_timestamp();
            UPDATE agent_jobs.jobs j
                SET lease_until = least(j.deadline_at, now_at + make_interval(secs => policy.lease_seconds))
                WHERE j.job_id = selected.job_id AND j.lease_until > now_at AND j.deadline_at > now_at
                RETURNING j.lease_until INTO renewed_until;
            RETURN renewed_until;
        END
        $function$;

        -- An execution failure is not a successful validation. Runtime has no success/acceptance operation.
        CREATE FUNCTION agent_jobs.fail(p_job_id text, p_attempt int, p_token uuid,
            p_failure_code text, p_transient boolean)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            selected agent_jobs.jobs%ROWTYPE;
            policy record;
            now_at timestamptz;
            retry_at timestamptz;
            retry_allowed boolean;
        BEGIN
            IF p_failure_code IS NULL OR p_failure_code !~ '^[a-z][a-z0-9-]{0,63}$'
                OR p_transient IS NULL THEN
                RAISE EXCEPTION 'Invalid safe failure code' USING ERRCODE = '22023';
            END IF;
            selected := agent_jobs.current_attempt(p_job_id, p_attempt, p_token);
            IF selected.job_id IS NULL THEN RETURN false; END IF;
            SELECT * INTO policy FROM agent_jobs.lifecycle_policy();
            now_at := clock_timestamp();
            IF selected.lease_until <= now_at OR selected.deadline_at <= now_at THEN RETURN false; END IF;
            retry_at := now_at + make_interval(secs => policy.retry_seconds);
            retry_allowed := p_transient AND selected.attempt_number < policy.maximum_attempts
                AND retry_at < selected.deadline_at;

            UPDATE agent_jobs.attempts a SET ended_at = now_at, outcome = p_failure_code
                WHERE a.job_id = selected.job_id AND a.attempt_number = p_attempt
                    AND a.lease_token = p_token AND a.ended_at IS NULL;
            IF NOT FOUND THEN RAISE EXCEPTION 'Current attempt is not open'; END IF;

            UPDATE agent_jobs.jobs j SET state = CASE WHEN retry_allowed THEN 'ready' ELSE 'failed' END,
                lease_until = NULL, lease_token = NULL, available_at = retry_at,
                failure_code = CASE WHEN retry_allowed THEN NULL ELSE p_failure_code END,
                finished_at = CASE WHEN retry_allowed THEN NULL ELSE now_at END
                WHERE j.job_id = selected.job_id;
            RETURN true;
        END
        $function$;

        -- Backend reconciliation may settle an expired job without an active lease.
        CREATE FUNCTION agent_jobs.reconcile()
        RETURNS integer LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            selected agent_jobs.jobs%ROWTYPE;
            policy record;
            now_at timestamptz;
            retry_at timestamptz;
            reason text;
            retry_allowed boolean;
            changed int := 0;
            blocked_count int;
        BEGIN
            SELECT * INTO policy FROM agent_jobs.lifecycle_policy();
            FOR selected IN
                SELECT j.* FROM agent_jobs.jobs j
                WHERE (j.state = 'ready' AND j.deadline_at <= clock_timestamp())
                    OR (j.state = 'leased' AND (j.deadline_at <= clock_timestamp()
                        OR j.lease_until <= clock_timestamp()))
                ORDER BY j.job_id FOR UPDATE OF j SKIP LOCKED
            LOOP
                now_at := clock_timestamp();
                reason := CASE WHEN selected.deadline_at <= now_at THEN 'deadline' ELSE 'lease-expired' END;
                retry_at := coalesce(selected.lease_until, now_at) + make_interval(secs => policy.retry_seconds);
                retry_allowed := selected.state = 'leased' AND selected.deadline_at > now_at
                    AND selected.attempt_number < policy.maximum_attempts AND retry_at < selected.deadline_at;
                IF selected.state = 'leased' THEN
                    UPDATE agent_jobs.attempts a SET ended_at = now_at, outcome = reason
                        WHERE a.job_id = selected.job_id AND a.attempt_number = selected.attempt_number
                            AND a.lease_token = selected.lease_token AND a.ended_at IS NULL;
                    IF NOT FOUND THEN RAISE EXCEPTION 'Expired attempt is not open'; END IF;
                END IF;
                UPDATE agent_jobs.jobs j SET state = CASE WHEN retry_allowed THEN 'ready' ELSE 'failed' END,
                    lease_until = NULL, lease_token = NULL, available_at = retry_at,
                    failure_code = CASE WHEN retry_allowed THEN NULL ELSE reason END,
                    finished_at = CASE WHEN retry_allowed THEN NULL ELSE now_at END
                    WHERE j.job_id = selected.job_id;
                changed := changed + 1;
            END LOOP;

            WITH RECURSIVE blocked(id) AS (
                SELECT d.job_id FROM agent_jobs.dependencies d
                JOIN agent_jobs.jobs p ON p.job_id = d.prerequisite_job_id
                JOIN agent_jobs.jobs j ON j.job_id = d.job_id
                WHERE d.kind = 'requires_success' AND j.state = 'ready' AND p.state IN ('failed', 'blocked')
                UNION
                SELECT d.job_id FROM agent_jobs.dependencies d
                JOIN blocked b ON b.id = d.prerequisite_job_id
                JOIN agent_jobs.jobs j ON j.job_id = d.job_id
                WHERE d.kind = 'requires_success' AND j.state = 'ready'
            )
            UPDATE agent_jobs.jobs j SET state = 'blocked', failure_code = 'prerequisite-failed',
                finished_at = clock_timestamp()
                FROM blocked b WHERE j.job_id = b.id AND j.state = 'ready';
            GET DIAGNOSTICS blocked_count = ROW_COUNT;
            RETURN changed + blocked_count;
        END
        $function$;

        REVOKE ALL ON ALL FUNCTIONS IN SCHEMA agent_jobs FROM PUBLIC;
        GRANT USAGE ON SCHEMA agent_jobs TO orgpilot_api, orgpilot_agent_runtime;
        GRANT EXECUTE ON FUNCTION agent_jobs.lifecycle_policy() TO orgpilot_api, orgpilot_agent_runtime;
        GRANT EXECUTE ON FUNCTION agent_jobs.enqueue(text, text, text, text, text, jsonb, timestamptz, text, jsonb),
            agent_jobs.reconcile() TO orgpilot_api;
        GRANT EXECUTE ON FUNCTION agent_jobs.claim(text[]), agent_jobs.renew(text, int, uuid),
            agent_jobs.fail(text, int, uuid, text, boolean) TO orgpilot_agent_runtime;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION agent_jobs.reconcile();
        DROP FUNCTION agent_jobs.fail(text, int, uuid, text, boolean);
        DROP FUNCTION agent_jobs.renew(text, int, uuid);
        DROP FUNCTION agent_jobs.current_attempt(text, int, uuid);
        DROP FUNCTION agent_jobs.claim(text[]);
        DROP FUNCTION agent_jobs.enqueue(text, text, text, text, text, jsonb, timestamptz, text, jsonb);
        DROP FUNCTION agent_jobs.lifecycle_policy();
        REVOKE USAGE ON SCHEMA agent_jobs FROM orgpilot_api, orgpilot_agent_runtime;
        """);
}
