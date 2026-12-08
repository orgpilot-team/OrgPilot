using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261204140000_ModelCallLedger")]
public sealed class ModelCallLedger : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE agent_jobs.model_calls (
            call_id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
            run_id text NOT NULL REFERENCES run_control.runs(id),
            job_id text NOT NULL,
            attempt_number int NOT NULL,
            step_key text NOT NULL CHECK (btrim(step_key) <> ''),
            ordinal int NOT NULL CHECK (ordinal BETWEEN 1 AND 3),
            request_hash text NOT NULL CHECK (request_hash ~ '^[0-9a-f]{64}$'),
            provider text NOT NULL CHECK (btrim(provider) <> ''),
            model text NOT NULL CHECK (btrim(model) <> ''),
            input_bound int NOT NULL CHECK (input_bound > 0),
            output_bound int NOT NULL CHECK (output_bound > 0),
            input_rate numeric NOT NULL CHECK (input_rate BETWEEN 0 AND 1000000),
            output_rate numeric NOT NULL CHECK (output_rate BETWEEN 0 AND 1000000),
            reserved_usd numeric NOT NULL CHECK (reserved_usd >= 0),
            charged_usd numeric NOT NULL CHECK (charged_usd >= 0),
            input_tokens int CHECK (input_tokens >= 0),
            output_tokens int CHECK (output_tokens >= 0),
            state text NOT NULL CHECK (state IN ('reserved','succeeded','failed','unknown')),
            retryable boolean NOT NULL DEFAULT false,
            failure_code text,
            completion text,
            latency_ms int CHECK (latency_ms >= 0),
            trace_id text NOT NULL,
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            finished_at timestamptz,
            UNIQUE (job_id, step_key, ordinal),
            FOREIGN KEY (job_id, attempt_number) REFERENCES agent_jobs.attempts(job_id, attempt_number),
            CHECK ((input_tokens IS NULL) = (output_tokens IS NULL)),
            CHECK ((state = 'reserved') = (finished_at IS NULL)),
            CHECK ((state = 'succeeded') = (completion IS NOT NULL)),
            CHECK ((state IN ('failed','unknown')) = (failure_code IS NOT NULL))
        );
        CREATE INDEX model_calls_run ON agent_jobs.model_calls (run_id);
        REVOKE ALL ON agent_jobs.model_calls FROM PUBLIC;

        -- The replay run is the durable budget account for every scheduled and scripted
        -- workload on that evaluation day. Lock it to serialize all budget reservations.
        CREATE FUNCTION agent_jobs.reserve_model_call(p_job text, p_attempt int, p_token uuid,
            p_step text, p_hash text, p_provider text, p_model text,
            p_input_bound int, p_output_bound int, p_input_rate numeric, p_output_rate numeric)
        RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            prior agent_jobs.model_calls%ROWTYPE;
            reservation numeric;
            spent numeric;
            next_ordinal int := 1;
            id uuid;
        BEGIN
            j := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF j.job_id IS NULL THEN RETURN jsonb_build_object('status','lease-lost'); END IF;
            IF j.run_id IS NULL THEN RETURN jsonb_build_object('status','budget-context-unavailable'); END IF;
            IF p_step IS NULL OR btrim(p_step) = '' OR p_hash IS NULL OR p_hash !~ '^[0-9a-f]{64}$'
                OR p_provider IS NULL OR btrim(p_provider) = ''
                OR p_model IS NULL OR btrim(p_model) = ''
                OR p_input_bound IS NULL OR p_input_bound <= 0
                OR p_output_bound IS NULL OR p_output_bound <= 0
                OR p_input_rate IS NULL OR p_input_rate NOT BETWEEN 0 AND 1000000
                OR p_output_rate IS NULL OR p_output_rate NOT BETWEEN 0 AND 1000000 THEN
                RAISE EXCEPTION 'Invalid model call limits' USING ERRCODE = '22023';
            END IF;
            PERFORM 1 FROM run_control.runs r WHERE r.id = j.run_id FOR UPDATE;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RETURN jsonb_build_object('status','lease-lost');
            END IF;

            SELECT c.* INTO prior FROM agent_jobs.model_calls c
                WHERE c.job_id = p_job AND c.step_key = p_step ORDER BY c.ordinal DESC LIMIT 1;
            IF FOUND THEN
                IF prior.request_hash <> p_hash OR prior.provider <> p_provider OR prior.model <> p_model
                    OR prior.input_bound <> p_input_bound OR prior.output_bound <> p_output_bound
                    OR prior.input_rate <> p_input_rate OR prior.output_rate <> p_output_rate THEN
                    RAISE EXCEPTION 'Model step identity conflict' USING ERRCODE = '22023';
                END IF;
                IF prior.state = 'succeeded' THEN
                    RETURN jsonb_build_object('status','completed','call_id',prior.call_id,'content',prior.completion);
                END IF;
                IF prior.state = 'reserved' AND prior.attempt_number = p_attempt THEN
                    RETURN jsonb_build_object('status','in-flight');
                END IF;
                IF prior.ordinal >= 3 OR (prior.state <> 'reserved' AND NOT prior.retryable) THEN
                    RETURN jsonb_build_object('status','call-exhausted');
                END IF;
                -- An interrupted call remains conservatively charged. Do not send it again
                -- with the same receipt, even when the provider might not have received it.
                next_ordinal := prior.ordinal + 1;
            END IF;

            reservation := (p_input_bound::numeric * p_input_rate
                + p_output_bound::numeric * p_output_rate) / 1000000;
            SELECT coalesce(sum(c.charged_usd),0) INTO spent FROM agent_jobs.model_calls c WHERE c.run_id = j.run_id;
            IF spent + reservation > 5 OR EXISTS (
                SELECT 1 FROM agent_jobs.model_calls c WHERE c.run_id = j.run_id AND c.failure_code = 'usage-bound-exceeded'
            ) THEN RETURN jsonb_build_object('status','budget-exhausted'); END IF;

            INSERT INTO agent_jobs.model_calls (run_id, job_id, attempt_number, step_key, ordinal,
                request_hash, provider, model, input_bound, output_bound, input_rate, output_rate,
                reserved_usd, charged_usd, state, trace_id)
            VALUES (j.run_id, j.job_id, p_attempt, p_step, next_ordinal, p_hash, p_provider, p_model,
                p_input_bound, p_output_bound, p_input_rate, p_output_rate, reservation, reservation, 'reserved', j.trace_id)
            RETURNING call_id INTO id;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Lease expired during model reservation' USING ERRCODE = '55000';
            END IF;
            RETURN jsonb_build_object('status','reserved','call_id',id,'ordinal',next_ordinal);
        END
        $function$;

        CREATE FUNCTION agent_jobs.settle_model_call(p_job text, p_attempt int, p_token uuid,
            p_call uuid, p_state text, p_input int, p_output int, p_latency int,
            p_content text, p_failure text, p_retryable boolean)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp
        AS $function$
        DECLARE
            j agent_jobs.jobs%ROWTYPE;
            c agent_jobs.model_calls%ROWTYPE;
            cost numeric;
            final_state text := p_state;
            final_content text := p_content;
            failure text := p_failure;
            retry_allowed boolean := p_retryable;
        BEGIN
            j := agent_jobs.current_attempt(p_job,p_attempt,p_token);
            IF j.job_id IS NULL THEN RETURN false; END IF;
            SELECT m.* INTO c FROM agent_jobs.model_calls m WHERE m.call_id = p_call
                AND m.job_id = p_job AND m.attempt_number = p_attempt FOR UPDATE;
            IF NOT FOUND THEN RETURN false; END IF;
            IF c.state <> 'reserved' THEN
                -- A lost settlement reply is handled by recovering the committed receipt.
                RETURN false;
            END IF;
            IF p_state IS NULL OR p_state NOT IN ('succeeded','failed','unknown')
                OR p_retryable IS NULL OR p_latency IS NULL OR p_latency < 0
                OR (p_input IS NULL) <> (p_output IS NULL)
                OR p_input < 0 OR p_output < 0
                OR (p_state = 'succeeded' AND (p_content IS NULL OR p_input IS NULL OR p_failure IS NOT NULL))
                OR (p_state <> 'succeeded' AND (p_content IS NOT NULL OR p_failure IS NULL
                    OR p_failure !~ '^[a-z][a-z0-9-]{0,63}$'))
            THEN RAISE EXCEPTION 'Invalid model call settlement' USING ERRCODE = '22023'; END IF;

            cost := c.reserved_usd;
            IF p_input IS NOT NULL THEN
                cost := (p_input::numeric * c.input_rate + p_output::numeric * c.output_rate) / 1000000;
            END IF;
            IF p_input > c.input_bound OR p_output > c.output_bound THEN
                final_state := 'failed';
                final_content := NULL;
                failure := 'usage-bound-exceeded';
                retry_allowed := false;
                cost := greatest(cost,c.reserved_usd);
            END IF;
            -- Do not release an uncertain reservation. Provider reconciliation is operational.
            IF final_state = 'unknown' THEN cost := greatest(cost,c.reserved_usd); END IF;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN RETURN false; END IF;
            UPDATE agent_jobs.model_calls m SET state = final_state, completion = final_content,
                failure_code = failure, retryable = retry_allowed, input_tokens = p_input,
                output_tokens = p_output, charged_usd = cost, latency_ms = p_latency,
                finished_at = clock_timestamp() WHERE m.call_id = p_call;
            RETURN true;
        END
        $function$;

        REVOKE ALL ON FUNCTION agent_jobs.reserve_model_call(text,int,uuid,text,text,text,text,int,int,numeric,numeric),
            agent_jobs.settle_model_call(text,int,uuid,uuid,text,int,int,int,text,text,boolean) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION agent_jobs.reserve_model_call(text,int,uuid,text,text,text,text,int,int,numeric,numeric),
            agent_jobs.settle_model_call(text,int,uuid,uuid,text,int,int,int,text,text,boolean) TO orgpilot_agent_runtime;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION agent_jobs.settle_model_call(text,int,uuid,uuid,text,int,int,int,text,text,boolean);
        DROP FUNCTION agent_jobs.reserve_model_call(text,int,uuid,text,text,text,text,int,int,numeric,numeric);
        DROP TABLE agent_jobs.model_calls;
        """);
}
