using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261204170000_ScopedReportKpiDefinition")]
public sealed class ScopedReportKpiDefinition : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION kpi.read_scoped_report_definition(requested_query text)
        RETURNS TABLE (definition_id text, kpi_id text, scope_id text, name_fa text, unit text,
            direction integer, rule text, target numeric, warn numeric, crit numeric,
            display_precision integer, dependencies text[])
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT d."Id"::text, d."KpiId"::text, d."EntityId"::text, d."Name"::text,
                d."Unit"::text, d."Direction", d."Rule", d."Target", d."Warn", d."Crit",
                d."Precision", d."Dependencies"
            FROM kpi.query_runs q
            JOIN kpi.definitions d ON d."Id" = q."DefinitionId"
            JOIN snapshots.snapshots s ON s."Id" = q."SnapshotId"
            WHERE q."Id" = requested_query
                AND q."KpiId" = d."KpiId" AND q."Unit" = d."Unit"
                AND q."Precision" IS NOT DISTINCT FROM d."Precision"
                AND scoped_evidence.has_grant(q."SnapshotId", 'metrics', 'monitor-performance', d."EntityId")
                AND EXISTS (SELECT 1 FROM kpi.eligible_versions e WHERE e."DefinitionId" = d."Id")
                AND EXISTS (
                    SELECT 1 FROM jsonb_array_elements(s."Payload" -> 'Versions' -> 'KpiVersions') v
                    WHERE v ->> 'DefinitionId' = d."Id" AND v ->> 'KpiId' = d."KpiId")
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_report_definition(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_report_definition(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION kpi.read_scoped_report_definition(text);");
}
