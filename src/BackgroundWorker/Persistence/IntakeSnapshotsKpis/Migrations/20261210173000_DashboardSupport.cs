using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261210173000_DashboardSupport")]
public sealed class DashboardSupport : Migration
{
    // SQL-owned immutable projection, inaccessible to API except through the scoped catalog.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE kpi.dashboard_support (
            query_id varchar(64) PRIMARY KEY REFERENCES kpi.query_runs("Id"),
            result_hash text NOT NULL,
            baseline numeric NULL, status text NULL CHECK (status IN ('normal','warning','critical')),
            numerator bigint NULL CHECK (numerator>=0), population bigint NULL CHECK (population>=0),
            CHECK (numerator IS NULL OR (population IS NOT NULL AND numerator<=population))
        );
        REVOKE ALL ON kpi.dashboard_support FROM PUBLIC;
        CREATE FUNCTION kpi.record_dashboard_support(p_query text,p_hash text,p_baseline numeric,p_status text,p_numerator bigint,p_population bigint)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $support$
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                WHERE q."Id"=p_query AND q."ResultHash"=p_hash AND d."Dimension" IS NULL
                    AND q."Sql"=d."PostgreSql"
                    AND (p_numerator IS NULL OR q."KpiId"='K_ORG_ONTIME')
                    AND (p_population IS NULL OR q."KpiId" IN ('K_ORG_ONTIME','K_ORG_CSAT')))
                THEN RETURN false; END IF;
            INSERT INTO kpi.dashboard_support VALUES(p_query,p_hash,p_baseline,p_status,p_numerator,p_population)
                ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.dashboard_support s WHERE s.query_id=p_query AND s.result_hash=p_hash
                AND s.baseline IS NOT DISTINCT FROM p_baseline AND s.status IS NOT DISTINCT FROM p_status
                AND s.numerator IS NOT DISTINCT FROM p_numerator AND s.population IS NOT DISTINCT FROM p_population);
        END
        $support$;
        REVOKE ALL ON FUNCTION kpi.record_dashboard_support(text,text,numeric,text,bigint,bigint) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.record_dashboard_support(text,text,numeric,text,bigint,bigint) TO orgpilot_worker;
        DROP FUNCTION kpi.read_scoped_dashboard_catalog(text,text);
        CREATE FUNCTION kpi.read_scoped_dashboard_catalog(p_snapshot text,p_scope text)
        RETURNS TABLE(kpi_id text,definition_id text,label text,unit text,direction integer,
            rule text,window_kind text,target text,warn text,crit text,history_start date,
            reference_status text,threshold_status text,source_query_id text,baseline text,numerator text,population text)
        LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $catalog$
            SELECT d.kpi_id,d.definition_id,d.name_fa,d.unit,d.direction,d.rule,
                CASE definition."Window" WHEN 0 THEN 'day' WHEN 1 THEN 'rolling7'
                    WHEN 2 THEN 'rolling30' WHEN 3 THEN 'month-to-date' WHEN 4 THEN 'history' END,
                d.target::text,d.warn::text,d.crit::text,
                (SELECT min(p."Date") FROM kpi.query_points p WHERE p."QueryId"=q."Id"
                    AND p."Dimension" IS NULL AND p."Date"<=projection.cutoff),
                point."Status",
                CASE WHEN support.query_id IS NOT NULL THEN support.status WHEN d.rule='threshold' AND point."Status"='available' AND d.direction IN (-1,1)
                    AND d.target IS NOT NULL AND d.warn IS NOT NULL AND d.crit IS NOT NULL
                    THEN CASE WHEN d.direction*(point."Value"-d.crit)<=0 THEN 'critical'
                        WHEN d.direction*(point."Value"-d.warn)<=0 THEN 'warning' ELSE 'normal' END END,
                q."Id"::text,support.baseline::text,support.numerator::text,support.population::text
            FROM kpi.query_runs q
            JOIN scoped_evidence.projections projection ON projection.snapshot_id=q."SnapshotId"
            JOIN kpi.definitions definition ON definition."Id"=q."DefinitionId"
            JOIN kpi.report_query_checks receipt ON receipt.query_id=q."Id" AND receipt.result_hash=q."ResultHash"
            CROSS JOIN LATERAL kpi.read_scoped_report_definition(q."Id") d
            LEFT JOIN kpi.dashboard_support support ON support.query_id=q."Id" AND support.result_hash=q."ResultHash"
            LEFT JOIN kpi.query_points point ON point."QueryId"=q."Id"
                AND point."Date"=projection.cutoff AND point."Dimension" IS NULL
            WHERE q."SnapshotId"=p_snapshot AND d.scope_id=p_scope AND definition."Dimension" IS NULL
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
            ORDER BY d.kpi_id COLLATE "C" LIMIT 257
        $catalog$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_dashboard_catalog(text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_dashboard_catalog(text,text) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP FUNCTION kpi.read_scoped_dashboard_catalog(text,text);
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
        DROP FUNCTION kpi.record_dashboard_support(text,text,numeric,text,bigint,bigint);
        DROP TABLE kpi.dashboard_support;
        """);
}
