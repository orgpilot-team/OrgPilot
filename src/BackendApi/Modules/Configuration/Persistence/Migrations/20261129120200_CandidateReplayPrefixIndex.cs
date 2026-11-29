using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackendApi.Modules.Configuration.Migrations;

[DbContext(typeof(ConfigurationDbContext))]
[Migration("20261129120200_CandidateReplayPrefixIndex")]
public sealed class CandidateReplayPrefixIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE INDEX "IX_candidates_CommandId_replay_prefix"
            ON configuration.candidates (left("CommandId", 7))
            WHERE left("CommandId", 7) = 'replay:';
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP INDEX configuration.\"IX_candidates_CommandId_replay_prefix\";");
}
