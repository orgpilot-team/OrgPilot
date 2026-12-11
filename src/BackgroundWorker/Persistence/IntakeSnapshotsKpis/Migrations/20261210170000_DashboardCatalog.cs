using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261210170000_DashboardCatalog")]
public sealed class DashboardCatalog : Migration
{
    // Discover even unavailable scalar observations from the pinned query run. The same
    // definition eligibility, scope grant and independent query receipt as history apply.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION kpi.read_scoped_dashboard_catalog(p_snapshot text,p_scope text)
        RETURNS TABLE(kpi_id text,definition_id text,label text,unit text,direction integer,
            rule text,window_kind text,target text,warn text,crit text,history_start date,
            reference_status text,threshold_status text,source_query_id text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $catalog$
            SELECT d.kpi_id,d.definition_id,d.name_fa,d.unit,d.direction,d.rule,
                CASE definition."Window" WHEN 0 THEN 'day' WHEN 1 THEN 'rolling7'
                    WHEN 2 THEN 'rolling30' WHEN 3 THEN 'month-to-date' WHEN 4 THEN 'history' END,
                d.target::text,d.warn::text,d.crit::text,
                (SELECT min(p."Date") FROM kpi.query_points p WHERE p."QueryId"=q."Id"
                    AND p."Dimension" IS NULL AND p."Date"<=projection.cutoff),
                point."Status",
                CASE WHEN d.rule='threshold' AND point."Status"='available' AND d.direction IN (-1,1)
                    AND d.target IS NOT NULL AND d.warn IS NOT NULL AND d.crit IS NOT NULL
                    THEN CASE WHEN d.direction*(point."Value"-d.crit)<=0 THEN 'critical'
                        WHEN d.direction*(point."Value"-d.warn)<=0 THEN 'warning' ELSE 'normal' END END,
                q."Id"::text
            FROM kpi.query_runs q
            JOIN scoped_evidence.projections projection ON projection.snapshot_id=q."SnapshotId"
            JOIN kpi.definitions definition ON definition."Id"=q."DefinitionId"
            JOIN kpi.report_query_checks receipt ON receipt.query_id=q."Id" AND receipt.result_hash=q."ResultHash"
            CROSS JOIN LATERAL kpi.read_scoped_report_definition(q."Id") d
            LEFT JOIN kpi.query_points point ON point."QueryId"=q."Id"
                AND point."Date"=projection.cutoff AND point."Dimension" IS NULL
            WHERE q."SnapshotId"=p_snapshot AND d.scope_id=p_scope AND definition."Dimension" IS NULL
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
            ORDER BY d.kpi_id COLLATE "C" LIMIT 257
        $catalog$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_dashboard_catalog(text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_dashboard_catalog(text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION kpi.read_scoped_dashboard_catalog(text,text);");
}
