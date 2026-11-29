using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.RunControl.Migrations;

[DbContext(typeof(ReplayDbContext))]
[Migration("20261129090000_DurableReplay")]
public sealed class DurableReplay : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE SCHEMA run_control;
        CREATE TABLE run_control.runs (
            id text PRIMARY KEY,
            replay_id text NOT NULL,
            drop_day int NOT NULL CHECK (drop_day >= 0),
            plan jsonb NOT NULL,
            due_at timestamptz NOT NULL,
            state text NOT NULL DEFAULT 'queued' CHECK (state IN ('queued','succeeded','incomplete')),
            trace_parent text NOT NULL,
            UNIQUE (replay_id, drop_day)
        );
        CREATE TABLE run_control.jobs (
            run_id text NOT NULL REFERENCES run_control.runs(id),
            stage text NOT NULL,
            sequence int NOT NULL,
            state text NOT NULL DEFAULT 'ready' CHECK (state IN ('ready','leased','succeeded','failed','blocked')),
            available_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            lease_until timestamptz,
            attempt int NOT NULL DEFAULT 0 CHECK (attempt >= 0),
            result text,
            failure text,
            finished_at timestamptz,
            PRIMARY KEY (run_id, stage),
            UNIQUE (run_id, sequence),
            CHECK ((state = 'leased') = (lease_until IS NOT NULL)),
            CHECK ((state = 'succeeded') = (result IS NOT NULL))
        );
        CREATE TABLE run_control.dependencies (
            run_id text NOT NULL,
            stage text NOT NULL,
            prerequisite text NOT NULL CHECK (stage <> prerequisite),
            PRIMARY KEY (run_id, stage, prerequisite),
            FOREIGN KEY (run_id, stage) REFERENCES run_control.jobs(run_id, stage),
            FOREIGN KEY (run_id, prerequisite) REFERENCES run_control.jobs(run_id, stage)
        );
        CREATE TABLE run_control.attempts (
            run_id text NOT NULL,
            stage text NOT NULL,
            number int NOT NULL,
            started_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            ended_at timestamptz,
            outcome text,
            trace_id text NOT NULL,
            PRIMARY KEY (run_id, stage, number),
            FOREIGN KEY (run_id, stage) REFERENCES run_control.jobs(run_id, stage)
        );
        CREATE INDEX jobs_claim ON run_control.jobs (state, available_at) WHERE state = 'ready';
        CREATE INDEX jobs_expiry ON run_control.jobs (lease_until) WHERE state = 'leased';
        GRANT USAGE ON SCHEMA run_control TO orgpilot_api, orgpilot_worker;
        GRANT SELECT ON ALL TABLES IN SCHEMA run_control TO orgpilot_api, orgpilot_worker;
        GRANT INSERT ON run_control.runs, run_control.jobs, run_control.dependencies TO orgpilot_api;
        GRANT UPDATE (state) ON run_control.runs TO orgpilot_api;
        GRANT UPDATE (state, available_at, lease_until, attempt, result, failure, finished_at)
            ON run_control.jobs TO orgpilot_worker;
        GRANT INSERT ON run_control.attempts TO orgpilot_worker;
        GRANT UPDATE (ended_at, outcome) ON run_control.attempts TO orgpilot_worker;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TABLE run_control.attempts, run_control.dependencies, run_control.jobs, run_control.runs;
        DROP SCHEMA run_control;
        """);
}
