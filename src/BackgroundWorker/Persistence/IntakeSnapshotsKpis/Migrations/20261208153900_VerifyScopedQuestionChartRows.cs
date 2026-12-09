using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261208153900_VerifyScopedQuestionChartRows")]
public sealed class VerifyScopedQuestionChartRows : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- A question may select a bounded subset of a registered query result. Verify every
        -- submitted row against that exact source; the scoped answer's own receipt is checked
        -- separately by atomic Backend acceptance. No raw KPI table read is granted.
        CREATE FUNCTION kpi.verify_scoped_question_chart_rows(p_snapshot text,p_scope text,
            p_source text,p_measure text,p_rows jsonb)
        RETURNS boolean LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF jsonb_typeof(p_rows) IS DISTINCT FROM 'array' THEN RETURN false; END IF;
            IF jsonb_array_length(p_rows) NOT BETWEEN 1 AND 256
                OR NOT kpi.has_scoped_report_query_check(p_source)
                OR NOT EXISTS (
                    SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                    WHERE q."Id"=p_source AND q."SnapshotId"=p_snapshot AND d."EntityId"=p_scope
                        AND d."KpiId"=p_measure
                        AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
                ) THEN RETURN false; END IF;
            RETURN NOT EXISTS (
                SELECT 1 FROM jsonb_array_elements(p_rows) r(value)
                WHERE r.value->>'source_query_id' IS DISTINCT FROM p_source
                    OR r.value->>'measure' IS DISTINCT FROM p_measure
                    OR (r.value ? 'scope_id' AND r.value->>'scope_id' IS DISTINCT FROM p_scope)
                    OR coalesce(jsonb_typeof(r.value->'value'),'') NOT IN ('number','null')
                    OR (SELECT count(*) FROM kpi.query_points p
                        JOIN kpi.query_runs q ON q."Id"=p."QueryId"
                        JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                        WHERE p."QueryId"=p_source
                            AND to_char(p."Date",'YYYY-MM-DD')=r.value->>'period'
                            AND nullif(btrim(d."Dimension"),'') IS NOT DISTINCT FROM
                                nullif(r.value->>'dimension_type','')
                            AND p."Dimension" IS NOT DISTINCT FROM nullif(r.value->>'dimension_value','')
                            AND jsonb_build_object('value',p."Value")->'value'=r.value->'value'
                            AND (p."Status"='available' OR p."Value" IS NULL)) <> 1
            );
        END
        $body$;
        REVOKE ALL ON FUNCTION kpi.verify_scoped_question_chart_rows(text,text,text,text,jsonb) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.verify_scoped_question_chart_rows(text,text,text,text,jsonb) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION kpi.verify_scoped_question_chart_rows(text,text,text,text,jsonb);");
}
