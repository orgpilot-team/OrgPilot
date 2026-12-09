using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261208151000_VerifyScopedReportChartPoints")]
public sealed class VerifyScopedReportChartPoints : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Return only a verification outcome, never unrestricted KPI rows.
        CREATE FUNCTION kpi.verify_scoped_report_chart_points(p_snapshot text, p_scope text,
            p_query text, p_measure text, p_type text, p_from date, p_through date, p_points jsonb)
        RETURNS boolean LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF p_type IS NULL OR p_type NOT IN ('line','bar') OR p_from IS NULL OR p_through IS NULL
                OR p_from > p_through OR p_through - p_from > 364
                OR (p_type = 'bar' AND p_from <> p_through)
                OR jsonb_typeof(p_points) IS DISTINCT FROM 'array'
            THEN RETURN false; END IF;
            IF jsonb_array_length(p_points) NOT BETWEEN 2 AND 2000
                OR NOT kpi.has_scoped_report_query_check(p_query)
            THEN RETURN false; END IF;

            IF NOT EXISTS (
                SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id" = q."DefinitionId"
                WHERE q."Id" = p_query AND q."SnapshotId" = p_snapshot
                    AND d."EntityId" = p_scope AND d."KpiId" = p_measure
                    AND ((p_type = 'line' AND nullif(btrim(d."Dimension"), '') IS NULL)
                        OR (p_type = 'bar' AND nullif(btrim(d."Dimension"), '') IS NOT NULL))
                    AND scoped_evidence.has_grant(p_snapshot, 'metrics', 'monitor-performance', p_scope)
            ) THEN RETURN false; END IF;

            IF EXISTS (
                SELECT 1 FROM kpi.query_points p WHERE p."QueryId" = p_query
                    AND p."Date" BETWEEN p_from AND p_through
                    AND ((p_type = 'line' AND p."Dimension" IS NOT NULL)
                        OR (p_type = 'bar' AND nullif(btrim(p."Dimension"), '') IS NULL)
                        OR (p."Status" <> 'available' AND p."Value" IS NOT NULL))
            ) THEN RETURN false; END IF;

            -- Multiset equality rejects missing, extra, duplicated, relabelled or changed
            -- values, including SQL NULL represented as JSON null. Compare numeric JSON
            -- values, not rounded text or JavaScript numbers.
            RETURN NOT EXISTS (
                WITH expected AS (
                    SELECT jsonb_build_object('category_id',
                        CASE WHEN p_type = 'line' THEN to_char(p."Date", 'YYYY-MM-DD')
                            ELSE p."Dimension" END, 'value', p."Value") AS point
                    FROM kpi.query_points p WHERE p."QueryId" = p_query
                        AND p."Date" BETWEEN p_from AND p_through
                ), supplied AS (
                    SELECT value AS point FROM jsonb_array_elements(p_points)
                )
                (SELECT point FROM expected EXCEPT ALL SELECT point FROM supplied)
                UNION ALL
                (SELECT point FROM supplied EXCEPT ALL SELECT point FROM expected)
            );
        END
        $body$;
        REVOKE ALL ON FUNCTION kpi.verify_scoped_report_chart_points(text,text,text,text,text,date,date,jsonb) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.verify_scoped_report_chart_points(text,text,text,text,text,date,date,jsonb) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION kpi.verify_scoped_report_chart_points(text,text,text,text,text,date,date,jsonb);");
}
