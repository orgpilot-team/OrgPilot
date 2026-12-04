using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261204183000_ReportQueryRecheck")]
public sealed class ReportQueryRecheck : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        -- A receipt records an independently executed registered query, not
        -- another copy of business values or a replacement for parity.
        CREATE TABLE kpi.report_query_checks (
            query_id varchar(64) PRIMARY KEY REFERENCES kpi.query_runs("Id"),
            result_hash text NOT NULL,
            checked_at timestamptz NOT NULL DEFAULT clock_timestamp(),
            trace_id text NOT NULL
        );
        REVOKE ALL ON kpi.report_query_checks FROM PUBLIC;

        CREATE FUNCTION kpi.report_query_matches(p_query text, p_hash text, p_points jsonb)
        RETURNS boolean LANGUAGE sql STABLE SET search_path = pg_catalog
        AS $body$
            SELECT EXISTS (
                SELECT 1 FROM kpi.query_runs q
                WHERE q."Id" = p_query AND q."ResultHash" = p_hash
                    AND p_points = (SELECT coalesce(jsonb_agg(jsonb_build_object(
                        'Date', p."Date", 'Dimension', p."Dimension", 'Value', p."Value",
                        'Status', p."Status") ORDER BY p."Ordinal"), '[]'::jsonb)
                        FROM kpi.query_points p WHERE p."QueryId" = q."Id"))
        $body$;

        CREATE FUNCTION kpi.has_report_query_check(p_query text, p_hash text, p_points jsonb)
        RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT kpi.report_query_matches(p_query,p_hash,p_points)
                AND EXISTS (SELECT 1 FROM kpi.report_query_checks c
                    WHERE c.query_id = p_query AND c.result_hash = p_hash)
        $body$;

        CREATE FUNCTION kpi.record_report_query_check(p_query text, p_hash text, p_points jsonb, p_trace text)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF NOT kpi.report_query_matches(p_query,p_hash,p_points) THEN RETURN false; END IF;
            INSERT INTO kpi.report_query_checks(query_id,result_hash,trace_id)
                VALUES(p_query,p_hash,p_trace) ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.report_query_checks c
                WHERE c.query_id = p_query AND c.result_hash = p_hash);
        END
        $body$;

        -- The API sees only verification eligibility for the exact authorized
        -- definition/query. It still checks the individual reported values.
        CREATE FUNCTION kpi.has_scoped_report_query_check(p_query text)
        RETURNS boolean LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT EXISTS (
                SELECT 1 FROM kpi.read_scoped_report_definition(p_query))
                AND EXISTS (
                    SELECT 1 FROM kpi.report_query_checks c
                    JOIN kpi.query_runs q ON q."Id" = c.query_id
                    WHERE c.query_id = p_query AND c.result_hash = q."ResultHash")
        $body$;
        REVOKE ALL ON FUNCTION kpi.report_query_matches(text,text,jsonb),
            kpi.has_report_query_check(text,text,jsonb), kpi.record_report_query_check(text,text,jsonb,text),
            kpi.has_scoped_report_query_check(text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.has_report_query_check(text,text,jsonb),
            kpi.record_report_query_check(text,text,jsonb,text) TO orgpilot_worker;
        GRANT EXECUTE ON FUNCTION kpi.has_scoped_report_query_check(text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION kpi.has_scoped_report_query_check(text);
        DROP FUNCTION kpi.record_report_query_check(text,text,jsonb,text);
        DROP FUNCTION kpi.has_report_query_check(text,text,jsonb);
        DROP FUNCTION kpi.report_query_matches(text,text,jsonb);
        DROP TABLE kpi.report_query_checks;
        """);
}
