using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.RunControl.Migrations;

[DbContext(typeof(ReplayDbContext))]
[Migration("20261129120000_RunClaimIndex")]
public sealed class RunClaimIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE INDEX runs_claim ON run_control.runs (state, due_at) WHERE state = 'queued';
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP INDEX run_control.runs_claim;");
}
