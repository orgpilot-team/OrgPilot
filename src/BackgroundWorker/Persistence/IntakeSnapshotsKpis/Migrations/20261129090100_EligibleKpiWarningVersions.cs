using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261129090100_EligibleKpiWarningVersions")]
public sealed class EligibleKpiWarningVersions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE VIEW kpi.eligible_warning_versions AS
        SELECT d."DefinitionId", d."ReceiptId", baseline."DictionaryHash", baseline."EntityId",
            baseline."KpiId", baseline."Warn" AS "PreviousWarn", variant."Warn"
        FROM kpi.eligible_versions d
        JOIN kpi.definitions variant ON variant."Id" = d."DefinitionId"
        JOIN kpi.definitions baseline ON baseline."KpiId" = variant."KpiId"
            AND baseline."DictionaryHash" = variant."DictionaryHash"
            AND baseline."Id" <> variant."Id"
            AND (to_jsonb(baseline) - 'Id' - 'Warn') = (to_jsonb(variant) - 'Id' - 'Warn')
        WHERE baseline."Warn" IS NOT NULL AND variant."Warn" IS DISTINCT FROM baseline."Warn"
            AND EXISTS (SELECT 1 FROM kpi.eligible_versions b WHERE b."DefinitionId" = baseline."Id");
        GRANT SELECT ON kpi.eligible_warning_versions TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP VIEW kpi.eligible_warning_versions;");
}
