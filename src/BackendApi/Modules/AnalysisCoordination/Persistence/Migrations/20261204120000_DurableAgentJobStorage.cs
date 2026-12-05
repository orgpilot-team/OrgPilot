using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Migrations;

[DbContext(typeof(AgentJobDbContext))]
[Migration("20261204120000_DurableAgentJobStorage")]
public sealed class DurableAgentJobStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SCHEMA agent_jobs;
        REVOKE ALL ON SCHEMA agent_jobs FROM PUBLIC;

        CREATE TABLE agent_jobs.jobs (
            job_id text PRIMARY KEY CHECK (btrim(job_id) <> ''),
            job_type text NOT NULL CHECK (btrim(job_type) <> ''),
            run_id text REFERENCES run_control.runs(id),
            logical_key text NOT NULL UNIQUE CHECK (btrim(logical_key) <> ''),
            input_context_ref text NOT NULL CHECK (btrim(input_context_ref) <> ''),
            trusted_context jsonb NOT NULL CHECK (jsonb_typeof(trusted_context) = 'object'),
            state text NOT NULL DEFAULT 'ready'
                CHECK (state IN ('ready', 'leased', 'succeeded', 'failed', 'blocked')),
            deadline_at timestamptz NOT NULL,
            available_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            plan_sealed_at timestamptz,
            lease_until timestamptz,
            lease_token uuid,
            attempt_number int NOT NULL DEFAULT 0 CHECK (attempt_number >= 0),
            result_ref text CHECK (btrim(result_ref) <> ''),
            validation_receipt_ref text CHECK (btrim(validation_receipt_ref) <> ''),
            failure_code text CHECK (btrim(failure_code) <> ''),
            trace_id text NOT NULL CHECK (btrim(trace_id) <> ''),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            finished_at timestamptz,
            CHECK ((state = 'leased') = (lease_until IS NOT NULL AND lease_token IS NOT NULL)),
            CHECK ((lease_until IS NULL) = (lease_token IS NULL)),
            CHECK (lease_until IS NULL OR lease_until <= deadline_at),
            CHECK (state NOT IN ('leased', 'succeeded') OR (attempt_number > 0 AND plan_sealed_at IS NOT NULL)),
            CHECK ((state = 'succeeded') = (result_ref IS NOT NULL AND validation_receipt_ref IS NOT NULL)),
            CHECK ((result_ref IS NULL) = (validation_receipt_ref IS NULL)),
            CHECK ((state IN ('failed', 'blocked')) = (failure_code IS NOT NULL)),
            CHECK ((state IN ('succeeded', 'failed', 'blocked')) = (finished_at IS NOT NULL))
        );

        CREATE TABLE agent_jobs.dependencies (
            job_id text NOT NULL REFERENCES agent_jobs.jobs(job_id),
            prerequisite_job_id text NOT NULL REFERENCES agent_jobs.jobs(job_id),
            kind text NOT NULL CHECK (kind IN ('requires_success', 'requires_completion')),
            PRIMARY KEY (job_id, prerequisite_job_id),
            CHECK (job_id <> prerequisite_job_id)
        );

        CREATE TABLE agent_jobs.attempts (
            job_id text NOT NULL REFERENCES agent_jobs.jobs(job_id),
            attempt_number int NOT NULL CHECK (attempt_number > 0),
            lease_token uuid NOT NULL UNIQUE,
            started_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            ended_at timestamptz,
            outcome text CHECK (btrim(outcome) <> ''),
            trace_id text NOT NULL CHECK (btrim(trace_id) <> ''),
            PRIMARY KEY (job_id, attempt_number),
            UNIQUE (job_id, attempt_number, lease_token),
            CHECK ((ended_at IS NULL) = (outcome IS NULL)),
            CHECK (ended_at IS NULL OR ended_at >= started_at)
        );

        ALTER TABLE agent_jobs.jobs ADD CONSTRAINT jobs_current_attempt_fkey
            FOREIGN KEY (job_id, attempt_number, lease_token)
            REFERENCES agent_jobs.attempts(job_id, attempt_number, lease_token)
            DEFERRABLE INITIALLY DEFERRED;

        CREATE TABLE agent_jobs.checkpoints (
            checkpoint_id text PRIMARY KEY CHECK (btrim(checkpoint_id) <> ''),
            job_id text NOT NULL,
            attempt_number int NOT NULL,
            sequence bigint NOT NULL CHECK (sequence > 0),
            graph_version text NOT NULL CHECK (btrim(graph_version) <> ''),
            schema_version text NOT NULL CHECK (btrim(schema_version) <> ''),
            input_context_ref text NOT NULL CHECK (btrim(input_context_ref) <> ''),
            state jsonb NOT NULL CHECK (jsonb_typeof(state) = 'object'),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            UNIQUE (job_id, sequence),
            FOREIGN KEY (job_id, attempt_number) REFERENCES agent_jobs.attempts(job_id, attempt_number)
        );

        CREATE TABLE agent_jobs.candidates (
            candidate_ref text PRIMARY KEY CHECK (btrim(candidate_ref) <> ''),
            job_id text NOT NULL,
            attempt_number int NOT NULL,
            candidate_kind text NOT NULL CHECK (candidate_kind IN ('generation', 'review', 'correction')),
            revision int NOT NULL CHECK (revision > 0),
            predecessor_ref text,
            input_context_ref text NOT NULL CHECK (btrim(input_context_ref) <> ''),
            payload jsonb NOT NULL,
            payload_hash text NOT NULL CHECK (btrim(payload_hash) <> ''),
            created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            trace_id text NOT NULL CHECK (btrim(trace_id) <> ''),
            UNIQUE (job_id, candidate_ref),
            UNIQUE (job_id, revision),
            FOREIGN KEY (job_id, attempt_number) REFERENCES agent_jobs.attempts(job_id, attempt_number),
            FOREIGN KEY (job_id, predecessor_ref) REFERENCES agent_jobs.candidates(job_id, candidate_ref),
            CHECK ((candidate_kind = 'generation') = (predecessor_ref IS NULL)),
            CHECK (predecessor_ref IS NULL OR predecessor_ref <> candidate_ref)
        );

        CREATE INDEX jobs_claim ON agent_jobs.jobs (available_at, deadline_at, job_id)
            WHERE state = 'ready' AND plan_sealed_at IS NOT NULL;
        CREATE INDEX jobs_expiry ON agent_jobs.jobs (lease_until) WHERE state = 'leased';
        CREATE INDEX jobs_deadline ON agent_jobs.jobs (deadline_at) WHERE state IN ('ready', 'leased');
        CREATE INDEX jobs_run ON agent_jobs.jobs (run_id) WHERE run_id IS NOT NULL;
        CREATE INDEX dependencies_prerequisite ON agent_jobs.dependencies (prerequisite_job_id);
        CREATE UNIQUE INDEX attempts_open ON agent_jobs.attempts (job_id) WHERE ended_at IS NULL;

        -- The storage increment deliberately exposes no runtime or API access.
        -- Subsequent migrations must grant only the reviewed scoped operations, not table-wide privileges.
        REVOKE ALL ON ALL TABLES IN SCHEMA agent_jobs FROM PUBLIC;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE agent_jobs.candidates, agent_jobs.checkpoints, agent_jobs.dependencies,
            agent_jobs.attempts, agent_jobs.jobs;
        DROP SCHEMA agent_jobs;
        """);
}
