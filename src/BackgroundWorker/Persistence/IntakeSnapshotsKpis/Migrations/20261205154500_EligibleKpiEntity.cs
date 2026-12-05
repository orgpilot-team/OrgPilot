using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.IntakeSnapshotsKpisMigrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261205154500_EligibleKpiEntity")]
public sealed class EligibleKpiEntity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE VIEW kpi.eligible_version_scopes AS
            SELECT d."Id" AS "DefinitionId", d."EntityId"
            FROM kpi.definitions d
            WHERE EXISTS (SELECT 1 FROM kpi.eligible_versions e WHERE e."DefinitionId" = d."Id");
        REVOKE ALL ON kpi.eligible_version_scopes FROM PUBLIC;
        GRANT SELECT ON kpi.eligible_version_scopes TO orgpilot_api, orgpilot_worker;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP VIEW kpi.eligible_version_scopes;
        """);
}
