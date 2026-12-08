using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261208120000_DailyModelBudget")]
public sealed class DailyModelBudget : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "run_id", schema: "agent_jobs", table: "model_calls", type: "text",
            nullable: true, oldClrType: typeof(string), oldType: "text");

        migrationBuilder.CreateIndex(name: "model_calls_product_day", schema: "agent_jobs",
            table: "model_calls", column: "created_at", filter: "run_id IS NULL");

        migrationBuilder.CreateTable(
            name: "model_budget_policy", schema: "agent_jobs",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                daily_usd = table.Column<decimal>(type: "numeric", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("model_budget_policy_pkey", row => row.id);
                table.CheckConstraint("model_budget_policy_singleton", "id = 1");
                table.CheckConstraint("model_budget_policy_daily_usd", "daily_usd >= 0 AND daily_usd <= 5");
            });

        migrationBuilder.InsertData(schema: "agent_jobs", table: "model_budget_policy",
            columns: ["id", "daily_usd"], columnTypes: ["integer", "numeric"], values: [1, 5m]);

        // PostgreSQL owns the atomic reservation, lease fencing and restricted function grants.
        migrationBuilder.Sql("""
        REVOKE ALL ON agent_jobs.model_budget_policy FROM PUBLIC, orgpilot_api, orgpilot_worker, orgpilot_agent_runtime;

        CREATE OR REPLACE FUNCTION agent_jobs.reserve_model_call(p_job text, p_attempt int, p_token uuid,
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
            daily_limit numeric;
            reserved_at timestamptz;
            day_start timestamptz;
        BEGIN
            j := agent_jobs.current_attempt(p_job, p_attempt, p_token);
            IF j.job_id IS NULL THEN RETURN jsonb_build_object('status','lease-lost'); END IF;
            IF j.run_id IS NULL AND j.job_type NOT IN ('AnswerManagerQuestion','AnalyzeDocument') THEN
                RETURN jsonb_build_object('status','budget-context-unavailable');
            END IF;
            IF p_step IS NULL OR btrim(p_step) = '' OR p_hash IS NULL OR p_hash !~ '^[0-9a-f]{64}$'
                OR p_provider IS NULL OR btrim(p_provider) = ''
                OR p_model IS NULL OR btrim(p_model) = ''
                OR p_input_bound IS NULL OR p_input_bound <= 0
                OR p_output_bound IS NULL OR p_output_bound <= 0
                OR p_input_rate IS NULL OR p_input_rate NOT BETWEEN 0 AND 1000000
                OR p_output_rate IS NULL OR p_output_rate NOT BETWEEN 0 AND 1000000 THEN
                RAISE EXCEPTION 'Invalid model call limits' USING ERRCODE = '22023';
            END IF;
            SELECT p.daily_usd INTO daily_limit FROM agent_jobs.model_budget_policy p WHERE p.id=1 FOR SHARE;
            IF NOT FOUND THEN RETURN jsonb_build_object('status','budget-context-unavailable'); END IF;
            reserved_at := clock_timestamp();
            day_start := date_trunc('day', reserved_at AT TIME ZONE 'UTC') AT TIME ZONE 'UTC';
            IF j.run_id IS NOT NULL THEN
                PERFORM 1 FROM run_control.runs r WHERE r.id = j.run_id FOR UPDATE;
            ELSE
                -- One product-wide account per UTC day, never one budget per manager or job.
                PERFORM pg_advisory_xact_lock(hashtextextended('product-model-budget:' ||
                    (day_start AT TIME ZONE 'UTC')::date::text,0));
            END IF;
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
            SELECT coalesce(sum(c.charged_usd),0) INTO spent FROM agent_jobs.model_calls c
            WHERE (j.run_id IS NOT NULL AND c.run_id = j.run_id)
                OR (j.run_id IS NULL AND c.run_id IS NULL AND c.created_at >= day_start
                    AND c.created_at < day_start + interval '24 hours');
            IF spent + reservation > daily_limit OR EXISTS (
                SELECT 1 FROM agent_jobs.model_calls c WHERE c.failure_code = 'usage-bound-exceeded'
                    AND ((j.run_id IS NOT NULL AND c.run_id = j.run_id)
                    OR (j.run_id IS NULL AND c.run_id IS NULL AND c.created_at >= day_start
                        AND c.created_at < day_start + interval '24 hours'))
            ) THEN RETURN jsonb_build_object('status','budget-exhausted'); END IF;

            INSERT INTO agent_jobs.model_calls (run_id, job_id, attempt_number, step_key, ordinal,
                request_hash, provider, model, input_bound, output_bound, input_rate, output_rate,
                reserved_usd, charged_usd, state, trace_id, created_at)
            VALUES (j.run_id, j.job_id, p_attempt, p_step, next_ordinal, p_hash, p_provider, p_model,
                p_input_bound, p_output_bound, p_input_rate, p_output_rate, reservation, reservation, 'reserved', j.trace_id, reserved_at)
            RETURNING call_id INTO id;
            IF j.lease_until <= clock_timestamp() OR j.deadline_at <= clock_timestamp() THEN
                RAISE EXCEPTION 'Lease expired during model reservation' USING ERRCODE = '55000';
            END IF;
            RETURN jsonb_build_object('status','reserved','call_id',id,'ordinal',next_ordinal);
        END
        $function$;

        CREATE OR REPLACE FUNCTION agent_jobs.settle_model_call(p_job text, p_attempt int, p_token uuid,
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
            -- Serialize a settlement (including an unexpected usage breach) against new
            -- reservations on the same account. An uncertain call remains fully reserved.
            IF c.run_id IS NOT NULL THEN
                PERFORM 1 FROM run_control.runs r WHERE r.id = c.run_id FOR UPDATE;
            ELSE
                PERFORM pg_advisory_xact_lock(hashtextextended('product-model-budget:' ||
                    (c.created_at AT TIME ZONE 'UTC')::date::text,0));
            END IF;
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
        """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Do not erase product usage receipts to roll back. The NOT NULL transition
        // deliberately fails if any product model call has already been recorded.
        migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION agent_jobs.reserve_model_call(p_job text, p_attempt int, p_token uuid,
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

        CREATE OR REPLACE FUNCTION agent_jobs.settle_model_call(p_job text, p_attempt int, p_token uuid,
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
        """);
        migrationBuilder.AlterColumn<string>(
            name: "run_id", schema: "agent_jobs", table: "model_calls", type: "text",
            nullable: false, oldClrType: typeof(string), oldType: "text", oldNullable: true);
        migrationBuilder.DropIndex("model_calls_product_day", "model_calls", "agent_jobs");
        migrationBuilder.DropTable("model_budget_policy", "agent_jobs");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildBaseline(modelBuilder);

    internal static void BuildBaseline(ModelBuilder modelBuilder)
    {
        AgentJobSchemaModel.BuildBaseline(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models.AgentModelCallsRow", entity =>
        {
            entity.Property<string>("RunId").HasColumnName("run_id").HasColumnType("text").IsRequired(false);
            entity.HasIndex("CreatedAt").HasDatabaseName("model_calls_product_day").HasFilter("run_id IS NULL");
            entity.HasOne("OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models.AgentRunControlKeyRow", null).WithMany()
                .HasForeignKey("RunId").IsRequired(false).OnDelete(DeleteBehavior.NoAction)
                .HasConstraintName("model_calls_run_id_fkey");
        });
        modelBuilder.Entity("OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models.AgentModelBudgetPolicyRow", entity =>
        {
            entity.ToTable("model_budget_policy", "agent_jobs", table =>
            {
                table.HasCheckConstraint("model_budget_policy_singleton", "id = 1");
                table.HasCheckConstraint("model_budget_policy_daily_usd", "daily_usd >= 0 AND daily_usd <= 5");
            });
            entity.Property<int>("Id").HasColumnName("id").HasColumnType("integer").ValueGeneratedNever();
            entity.Property<decimal>("DailyUsd").HasColumnName("daily_usd").HasColumnType("numeric");
            entity.HasKey("Id").HasName("model_budget_policy_pkey");
        });
    }
}
