using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Migrations;

[DbContext(typeof(ReplayDbContext))]
[Migration("20261207172000_ReplayInteractionReceipts")]
public sealed class ReplayInteractionReceipts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE run_control.interaction_receipts (
            run_id text NOT NULL REFERENCES run_control.runs(id),
            input_id text NOT NULL,
            kind text NOT NULL CHECK (kind IN ('question','upload','decision')),
            state text NOT NULL CHECK (state IN ('queued','applied','exported','failed','artifact_failed')),
            job_id text,
            failure_code text,
            updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            PRIMARY KEY (run_id,input_id),
            CHECK ((state IN ('failed','artifact_failed')) = (failure_code IS NOT NULL)),
            CHECK (state <> 'exported' OR kind = 'question'),
            CHECK (state <> 'artifact_failed' OR kind = 'question')
        );
        REVOKE ALL ON run_control.interaction_receipts FROM PUBLIC;
        GRANT SELECT, INSERT ON run_control.interaction_receipts TO orgpilot_api;
        GRANT UPDATE(state,job_id,failure_code,updated_at) ON run_control.interaction_receipts TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE run_control.interaction_receipts;");
}
