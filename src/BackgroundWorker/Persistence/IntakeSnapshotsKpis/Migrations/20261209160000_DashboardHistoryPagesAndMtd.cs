using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209160000_DashboardHistoryPagesAndMtd")]
public sealed class DashboardHistoryPagesAndMtd : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION kpi.read_scoped_dashboard_history_page(p_snapshot text, p_scope text,
            p_measures text[], p_from date, p_to date, p_dimension_type text, p_dimension_value text, p_limit int, p_before date, p_after_dimension text)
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
                    AND cardinality(p_measures)=1 AND d.kpi_id = ANY(p_measures)
                    AND p_from <= p_to AND p_to <= projection.cutoff
                    AND p_limit BETWEEN 1 AND 32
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
                AND (p_before IS NULL OR h.period<p_before OR
                    (h.period=p_before AND h.dimension_value COLLATE "C">coalesce(p_after_dimension,'') COLLATE "C"))
                AND EXISTS (
                    SELECT 1 FROM kpi.query_points point
                    WHERE point."QueryId" = q.query_id AND point."Date" = h.period
                        AND point."Dimension" IS NOT DISTINCT FROM nullif(h.dimension_value,'')
                        AND point."Status" = 'available' AND point."Value" = h.value)
            ORDER BY h.period DESC, h.measure COLLATE "C", h.dimension_type COLLATE "C",
                h.dimension_value COLLATE "C", h.source_query_id COLLATE "C"
            LIMIT greatest(0,least(coalesce(p_limit,0),32))
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_dashboard_history_page(text,text,text[],date,date,text,text,int,date,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_dashboard_history_page(text,text,text[],date,date,text,text,int,date,text) TO orgpilot_api;
        CREATE OR REPLACE FUNCTION kpi.record_period_population(p_query text,p_hash text,p_values jsonb)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF jsonb_typeof(p_values) IS DISTINCT FROM 'array' OR NOT EXISTS (
                SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                WHERE q."Id"=p_query AND q."ResultHash"=p_hash AND q."Sql"=d."PostgreSql"
                    AND q."KpiId" IN ('K_ORG_ONTIME','K_ORG_CSAT','K_ORG_FRT_MED','K_WF1_SLA','K_WF2_SLA','K_SAL_PAYFAIL','K_SAL_PAYFAIL_BY_CH','K_ENT_FC_SLA','K_DIG_SPEND','K_OPS_ONTIME','K_OPS_PICK_MED','K_WH_PICK_MED','K_WH_PICK_12H_PCT','K_WH_INSPECT_MED','K_SHP_HANDOVER_MED','K_SHP_ONTIME','K_SHP_ONTIME_BY_CITY','K_SHP_DELIV_DAYS_MED','K_SUP_FRT_MED','K_SUP_CSAT','K_RSP_FRT_MED','K_RSP_CSAT','K_CMP_RES_48H_PCT','K_CMP_RES_MED','K_RSP_FRT_2H_PCT','K_SAL_CONV','K_WH_DAMAGE_RATE','K_ORG_REV_MTD_ATTAIN','K_ENT_CONTRACT_MTD')
            ) THEN RETURN false; END IF;
            IF jsonb_array_length(p_values)=0 OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                GROUP BY a."From",a."Through",a."Dimension"
                HAVING count(*)<>1 OR a."From" IS NULL OR a."Through" IS NULL
                    OR a."Through"-a."From" NOT BETWEEN 1 AND 19 OR count(a."Value")<>1
            ) OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                WHERE (SELECT count(DISTINCT p."Date") FROM kpi.query_points p
                    WHERE p."QueryId"=p_query AND p."Dimension" IS NOT DISTINCT FROM a."Dimension"
                    AND p."Date" BETWEEN a."From" AND a."Through" AND p."Status"='available'
                    AND p."Value" IS NOT NULL)<>a."Through"-a."From"+1
            ) OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                JOIN kpi.query_runs q ON q."Id"=p_query
                WHERE (a."Through"-a."From"=30 AND q."KpiId" NOT IN ('K_ORG_REV_MTD_ATTAIN','K_ENT_CONTRACT_MTD'))
                    OR (q."KpiId" IN ('K_ORG_REV_MTD_ATTAIN','K_ENT_CONTRACT_MTD') AND
                        (a."Dimension" IS NOT NULL OR NOT EXISTS (
                            SELECT 1 FROM kpi.query_points p WHERE p."QueryId"=p_query
                                AND p."Date"=a."Through" AND p."Dimension" IS NULL
                                AND p."Status"='available' AND p."Value"=a."Value")))
            ) THEN RETURN false; END IF;
            INSERT INTO kpi.period_population(query_id,result_hash,values_json)
                VALUES(p_query,p_hash,p_values) ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.period_population r WHERE r.query_id=p_query
                AND r.result_hash=p_hash AND r.values_json=p_values);
        END
        $body$;
        CREATE OR REPLACE FUNCTION kpi.record_long_period_population(p_query text,p_hash text,p_values jsonb)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF jsonb_typeof(p_values) IS DISTINCT FROM 'array' OR NOT EXISTS (
                SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                WHERE q."Id"=p_query AND q."ResultHash"=p_hash AND q."Sql"=d."PostgreSql"
                    AND q."KpiId" IN ('K_ORG_ONTIME','K_ORG_CSAT','K_ORG_FRT_MED','K_WF1_SLA','K_WF2_SLA','K_SAL_PAYFAIL','K_SAL_PAYFAIL_BY_CH','K_ENT_FC_SLA','K_DIG_SPEND','K_OPS_ONTIME','K_OPS_PICK_MED','K_WH_PICK_MED','K_WH_PICK_12H_PCT','K_WH_INSPECT_MED','K_SHP_HANDOVER_MED','K_SHP_ONTIME','K_SHP_ONTIME_BY_CITY','K_SHP_DELIV_DAYS_MED','K_SUP_FRT_MED','K_SUP_CSAT','K_RSP_FRT_MED','K_RSP_CSAT','K_CMP_RES_48H_PCT','K_CMP_RES_MED','K_RSP_FRT_2H_PCT','K_SAL_CONV','K_WH_DAMAGE_RATE','K_ORG_REV_MTD_ATTAIN','K_ENT_CONTRACT_MTD')
            ) THEN RETURN false; END IF;
            IF jsonb_array_length(p_values)=0 OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                GROUP BY a."From",a."Through",a."Dimension"
                HAVING count(*)<>1 OR a."From" IS NULL OR a."Through" IS NULL
                    OR a."Through"-a."From" NOT BETWEEN 20 AND 30 OR count(a."Value")<>1
            ) OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                WHERE (SELECT count(DISTINCT p."Date") FROM kpi.query_points p
                    WHERE p."QueryId"=p_query AND p."Dimension" IS NOT DISTINCT FROM a."Dimension"
                    AND p."Date" BETWEEN a."From" AND a."Through" AND p."Status"='available'
                    AND p."Value" IS NOT NULL)<>a."Through"-a."From"+1
            ) OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                JOIN kpi.query_runs q ON q."Id"=p_query
                WHERE (a."Through"-a."From"=30 AND q."KpiId" NOT IN ('K_ORG_REV_MTD_ATTAIN','K_ENT_CONTRACT_MTD'))
                    OR (q."KpiId" IN ('K_ORG_REV_MTD_ATTAIN','K_ENT_CONTRACT_MTD') AND
                        (a."Dimension" IS NOT NULL OR NOT EXISTS (
                            SELECT 1 FROM kpi.query_points p WHERE p."QueryId"=p_query
                                AND p."Date"=a."Through" AND p."Dimension" IS NULL
                                AND p."Status"='available' AND p."Value"=a."Value")))
            ) THEN RETURN false; END IF;
            INSERT INTO kpi.long_period_population(query_id,result_hash,values_json)
                VALUES(p_query,p_hash,p_values) ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.long_period_population r WHERE r.query_id=p_query
                AND r.result_hash=p_hash AND r.values_json=p_values);
        END
        $body$;
        CREATE OR REPLACE FUNCTION kpi.read_scoped_long_period_population(p_snapshot text,p_scope text,p_measure text,
            p_query text,p_from date,p_to date,p_dimension_type text,p_dimension_value text)
        RETURNS numeric LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT a."Value"
            FROM kpi.long_period_population r
            JOIN kpi.query_runs q ON q."Id"=r.query_id AND q."ResultHash"=r.result_hash
            CROSS JOIN LATERAL jsonb_to_recordset(r.values_json) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
            WHERE r.query_id=p_query AND q."SnapshotId"=p_snapshot AND q."KpiId"=p_measure
                AND (p_to-p_from BETWEEN 20 AND 29 OR (p_to-p_from=30 AND p_measure IN ('K_ORG_REV_MTD_ATTAIN','K_ENT_CONTRACT_MTD')))
                AND a."From"=p_from AND a."Through"=p_to AND a."Dimension" IS NOT DISTINCT FROM p_dimension_value
                AND (p_dimension_type IS NULL)=(p_dimension_value IS NULL)
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
                AND (SELECT count(DISTINCT h.period)
                    FROM kpi.read_scoped_dashboard_history_page(p_snapshot,p_scope,ARRAY[p_measure],
                        p_from,p_to,p_dimension_type,p_dimension_value,32,NULL,NULL) h
                    WHERE h.query_id=p_query)=p_to-p_from+1
        $body$;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION kpi.read_scoped_long_period_population(p_snapshot text,p_scope text,p_measure text,
            p_query text,p_from date,p_to date,p_dimension_type text,p_dimension_value text)
        RETURNS numeric LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            SELECT a."Value"
            FROM kpi.long_period_population r
            JOIN kpi.query_runs q ON q."Id"=r.query_id AND q."ResultHash"=r.result_hash
            CROSS JOIN LATERAL jsonb_to_recordset(r.values_json) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
            WHERE r.query_id=p_query AND q."SnapshotId"=p_snapshot AND q."KpiId"=p_measure
                AND p_to-p_from BETWEEN 20 AND 29
                AND a."From"=p_from AND a."Through"=p_to AND a."Dimension" IS NOT DISTINCT FROM p_dimension_value
                AND (p_dimension_type IS NULL)=(p_dimension_value IS NULL)
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
                AND (SELECT count(DISTINCT h.period)
                    FROM kpi.read_scoped_dashboard_metric_history(p_snapshot,p_scope,ARRAY[p_measure],
                        p_from,p_to,p_dimension_type,p_dimension_value,31) h
                    WHERE h.query_id=p_query)=p_to-p_from+1
        $body$;
        CREATE OR REPLACE FUNCTION kpi.record_long_period_population(p_query text,p_hash text,p_values jsonb)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF jsonb_typeof(p_values) IS DISTINCT FROM 'array' OR NOT EXISTS (
                SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                WHERE q."Id"=p_query AND q."ResultHash"=p_hash AND q."Sql"=d."PostgreSql"
                    AND q."KpiId" IN ('K_ORG_ONTIME','K_ORG_CSAT','K_ORG_FRT_MED','K_WF1_SLA','K_WF2_SLA','K_SAL_PAYFAIL','K_SAL_PAYFAIL_BY_CH','K_ENT_FC_SLA','K_DIG_SPEND','K_OPS_ONTIME','K_OPS_PICK_MED','K_WH_PICK_MED','K_WH_PICK_12H_PCT','K_WH_INSPECT_MED','K_SHP_HANDOVER_MED','K_SHP_ONTIME','K_SHP_ONTIME_BY_CITY','K_SHP_DELIV_DAYS_MED','K_SUP_FRT_MED','K_SUP_CSAT','K_RSP_FRT_MED','K_RSP_CSAT','K_CMP_RES_48H_PCT','K_CMP_RES_MED','K_RSP_FRT_2H_PCT','K_SAL_CONV','K_WH_DAMAGE_RATE')
            ) THEN RETURN false; END IF;
            IF jsonb_array_length(p_values)=0 OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                GROUP BY a."From",a."Through",a."Dimension"
                HAVING count(*)<>1 OR a."From" IS NULL OR a."Through" IS NULL
                    OR a."Through"-a."From" NOT BETWEEN 20 AND 29 OR count(a."Value")<>1
            ) OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                WHERE (SELECT count(DISTINCT p."Date") FROM kpi.query_points p
                    WHERE p."QueryId"=p_query AND p."Dimension" IS NOT DISTINCT FROM a."Dimension"
                    AND p."Date" BETWEEN a."From" AND a."Through" AND p."Status"='available'
                    AND p."Value" IS NOT NULL)<>a."Through"-a."From"+1
            ) THEN RETURN false; END IF;
            INSERT INTO kpi.long_period_population(query_id,result_hash,values_json)
                VALUES(p_query,p_hash,p_values) ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.long_period_population r WHERE r.query_id=p_query
                AND r.result_hash=p_hash AND r.values_json=p_values);
        END
        $body$;
        CREATE OR REPLACE FUNCTION kpi.record_period_population(p_query text,p_hash text,p_values jsonb)
        RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
        BEGIN
            IF jsonb_typeof(p_values) IS DISTINCT FROM 'array' OR NOT EXISTS (
                SELECT 1 FROM kpi.query_runs q JOIN kpi.definitions d ON d."Id"=q."DefinitionId"
                WHERE q."Id"=p_query AND q."ResultHash"=p_hash AND q."Sql"=d."PostgreSql"
                    AND q."KpiId" IN ('K_ORG_ONTIME','K_ORG_CSAT','K_ORG_FRT_MED','K_WF1_SLA','K_WF2_SLA','K_SAL_PAYFAIL','K_SAL_PAYFAIL_BY_CH','K_ENT_FC_SLA','K_DIG_SPEND','K_OPS_ONTIME','K_OPS_PICK_MED','K_WH_PICK_MED','K_WH_PICK_12H_PCT','K_WH_INSPECT_MED','K_SHP_HANDOVER_MED','K_SHP_ONTIME','K_SHP_ONTIME_BY_CITY','K_SHP_DELIV_DAYS_MED','K_SUP_FRT_MED','K_SUP_CSAT','K_RSP_FRT_MED','K_RSP_CSAT','K_CMP_RES_48H_PCT','K_CMP_RES_MED','K_RSP_FRT_2H_PCT','K_SAL_CONV','K_WH_DAMAGE_RATE')
            ) THEN RETURN false; END IF;
            IF jsonb_array_length(p_values)=0 OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                GROUP BY a."From",a."Through",a."Dimension"
                HAVING count(*)<>1 OR a."From" IS NULL OR a."Through" IS NULL
                    OR a."Through"-a."From" NOT BETWEEN 1 AND 19 OR count(a."Value")<>1
            ) OR EXISTS (
                SELECT 1 FROM jsonb_to_recordset(p_values) AS a("From" date,"Through" date,"Dimension" text,"Value" numeric)
                WHERE (SELECT count(DISTINCT p."Date") FROM kpi.query_points p
                    WHERE p."QueryId"=p_query AND p."Dimension" IS NOT DISTINCT FROM a."Dimension"
                    AND p."Date" BETWEEN a."From" AND a."Through" AND p."Status"='available'
                    AND p."Value" IS NOT NULL)<>a."Through"-a."From"+1
            ) THEN RETURN false; END IF;
            INSERT INTO kpi.period_population(query_id,result_hash,values_json)
                VALUES(p_query,p_hash,p_values) ON CONFLICT(query_id) DO NOTHING;
            RETURN EXISTS (SELECT 1 FROM kpi.period_population r WHERE r.query_id=p_query
                AND r.result_hash=p_hash AND r.values_json=p_values);
        END
        $body$;
        DROP FUNCTION kpi.read_scoped_dashboard_history_page(text,text,text[],date,date,text,text,int,date,text);
        """);

    protected override void BuildTargetModel(ModelBuilder modelBuilder) =>
        DashboardThirtyDayPeriods.BuildModel(modelBuilder);
}
