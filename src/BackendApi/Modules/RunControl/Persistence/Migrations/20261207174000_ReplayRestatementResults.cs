using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.RunControl.Migrations;

[DbContext(typeof(ReplayDbContext))]
[Migration("20261207174000_ReplayRestatementResults")]
public sealed class ReplayRestatementResults : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE run_control.restatement_results (
            run_id text NOT NULL REFERENCES run_control.runs(id),
            original_run_id text NOT NULL REFERENCES run_control.runs(id),
            result_id text NOT NULL,
            original_snapshot_id text NOT NULL,
            reason text NOT NULL,
            PRIMARY KEY(run_id,original_run_id),
            CHECK (run_id <> original_run_id)
        );
        REVOKE ALL ON run_control.restatement_results FROM PUBLIC;
        GRANT SELECT, INSERT ON run_control.restatement_results TO orgpilot_worker;
        GRANT SELECT ON run_control.restatement_results TO orgpilot_api;
        """);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE run_control.restatement_results;");
}
