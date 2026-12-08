using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261204213000_ScopedVerifiedMetricHistory")]
public sealed class ScopedVerifiedMetricHistory : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- Reuse the scoped projection and the Worker-owned verification receipts.
        -- Selectors narrow an existing transaction grant; they never create one.
        CREATE FUNCTION kpi.read_scoped_verified_metric_history(p_snapshot text, p_scope text,
            p_measures text[], p_from date, p_to date, p_dimension_type text, p_dimension_value text, p_limit int)
        RETURNS TABLE (scope_id text, measure text, period date, dimension_type text, dimension_value text,
            value numeric, query_id text, definition_id text, unit text, display_precision int,
            name_fa text, dependencies text[])
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH verified_queries AS MATERIALIZED (
                SELECT q."Id" AS query_id, d.definition_id, d.kpi_id, d.scope_id,
                    d.unit, d.display_precision, d.name_fa, d.dependencies, definition."Dimension" AS dimension
                FROM kpi.query_runs q
                JOIN scoped_evidence.projections projection ON projection.snapshot_id = q."SnapshotId"
                JOIN kpi.definitions definition ON definition."Id" = q."DefinitionId"
                JOIN kpi.report_query_checks receipt ON receipt.query_id = q."Id"
                    AND receipt.result_hash = q."ResultHash"
                CROSS JOIN LATERAL kpi.read_scoped_report_definition(q."Id") d
                WHERE q."SnapshotId" = p_snapshot AND d.scope_id = p_scope
                    AND d.kpi_id = ANY(p_measures)
                    AND p_from <= p_to AND p_to <= projection.cutoff
                    AND p_limit BETWEEN 1 AND 21
                    AND (p_dimension_type IS NULL OR p_dimension_type IN ('channel','category','city'))
                    AND (p_dimension_value IS NULL OR p_dimension_type IS NOT NULL)
                    AND scoped_evidence.has_grant(p_snapshot, 'metrics', 'monitor-performance', p_scope)
            )
            SELECT h.scope_id, h.measure, h.period, nullif(h.dimension_type,''), nullif(h.dimension_value,''),
                h.value, q.query_id::text, q.definition_id, q.unit, q.display_precision, q.name_fa, q.dependencies
            FROM scoped_evidence.metric_history_points h
            JOIN verified_queries q ON q.query_id = h.source_query_id AND q.scope_id = h.scope_id
                AND q.kpi_id = h.measure
            WHERE h.snapshot_id = p_snapshot AND h.scope_id = p_scope
                AND h.period BETWEEN p_from AND p_to
                AND h.dimension_type = coalesce(p_dimension_type,'')
                AND (p_dimension_value IS NULL OR h.dimension_value = p_dimension_value)
                AND (h.dimension_type = '' OR h.dimension_type = q.dimension)
                AND EXISTS (
                    SELECT 1 FROM kpi.query_points point
                    WHERE point."QueryId" = q.query_id AND point."Date" = h.period
                        AND point."Dimension" IS NOT DISTINCT FROM nullif(h.dimension_value,'')
                        AND point."Status" = 'available' AND point."Value" = h.value)
            ORDER BY h.period DESC, h.measure COLLATE "C", h.dimension_type COLLATE "C",
                h.dimension_value COLLATE "C", h.source_query_id COLLATE "C"
            LIMIT greatest(0,least(coalesce(p_limit,0),21))
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_verified_metric_history(text,text,text[],date,date,text,text,int)
            FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_verified_metric_history(text,text,text[],date,date,text,text,int)
            TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION kpi.read_scoped_verified_metric_history(text,text,text[],date,date,text,text,int);
        """);
}
