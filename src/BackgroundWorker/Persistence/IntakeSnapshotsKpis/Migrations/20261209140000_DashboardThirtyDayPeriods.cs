using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209140000_DashboardThirtyDayPeriods")]
public sealed class DashboardThirtyDayPeriods : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "long_period_population",
            schema: "kpi",
            columns: table => new
            {
                query_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                result_hash = table.Column<string>(type: "text", nullable: false),
                values_json = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("long_period_population_pkey", row => row.query_id);
                table.ForeignKey(
                    name: "long_period_population_query_id_fkey",
                    column: row => row.query_id,
                    principalSchema: "kpi",
                    principalTable: "query_runs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.NoAction);
            });

        migrationBuilder.Sql("""
        REVOKE ALL ON kpi.long_period_population FROM PUBLIC;
        CREATE FUNCTION kpi.read_scoped_dashboard_metric_history(p_snapshot text, p_scope text,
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
                    AND cardinality(p_measures)=1 AND d.kpi_id = ANY(p_measures)
                    AND p_from <= p_to AND p_to <= projection.cutoff
                    AND p_limit BETWEEN 1 AND 31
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
            LIMIT greatest(0,least(coalesce(p_limit,0),31))
        $body$;
        CREATE FUNCTION kpi.read_scoped_dashboard_period_revenue(p_snapshot text,p_scope text,p_measure text,
            p_query text,p_from date,p_to date)
        RETURNS numeric LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH verified AS (
                SELECT h.period,h.value,h.query_id
                FROM kpi.read_scoped_dashboard_metric_history(p_snapshot,p_scope,ARRAY[p_measure],
                    p_from,p_to,NULL,NULL,31) h
                WHERE h.query_id=p_query
            ), amounts AS (
                SELECT a."Date" AS period,a."Value" AS amount
                FROM kpi.period_revenue r
                JOIN kpi.query_runs q ON q."Id"=r.query_id AND q."ResultHash"=r.result_hash
                CROSS JOIN LATERAL jsonb_to_recordset(r.amounts) AS a("Date" date,"Value" numeric)
                WHERE r.query_id=p_query AND q."SnapshotId"=p_snapshot AND q."KpiId"=p_measure
                    AND p_measure IN ('K_ORG_NET_REV','K_SAL_B2C_REV','K_MKT_REV')
                    AND a."Date" BETWEEN p_from AND p_to
            )
            SELECT CASE WHEN p_to-p_from BETWEEN 0 AND 29
                AND count(*)=p_to-p_from+1 AND count(DISTINCT v.period)=p_to-p_from+1
                AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
                THEN round(sum(a.amount)/1000000,1) END
            FROM verified v JOIN amounts a ON a.period=v.period AND round(a.amount/1000000,1)=v.value
        $body$;
        CREATE FUNCTION kpi.record_long_period_population(p_query text,p_hash text,p_values jsonb)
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
        CREATE FUNCTION kpi.read_scoped_long_period_population(p_snapshot text,p_scope text,p_measure text,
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
        CREATE OR REPLACE FUNCTION kpi.read_scoped_period_aggregation(p_snapshot text,p_scope text,p_measure text,p_queries text[])
        RETURNS text LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH registered(kpi_id,reference_sql,postgresql,method) AS (VALUES
                ('K_ORG_ORDERS','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN orders o ON date(o.created_at)=c.d GROUP BY c.d','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN orders o ON date(o.created_at)=c.d GROUP BY c.d','sum_daily_counts'),
                ('K_DIG_LEADS','SELECT date d, SUM(leads) value FROM mkt_daily GROUP BY 1','SELECT date d, SUM(leads) value FROM mkt_daily GROUP BY 1','sum_daily_counts'),
                ('K_MKT_ORDERS','SELECT date(created_at) d, COUNT(*) value FROM orders WHERE channel=''marketplace'' GROUP BY 1','SELECT date(created_at) d, COUNT(*) value FROM orders WHERE channel=''marketplace'' GROUP BY 1','sum_daily_counts'),
                ('K_SUP_TICKETS','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d GROUP BY c.d','sum_daily_counts'),
                ('K_RSP_TICKETS','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_RSP'' GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_RSP'' GROUP BY c.d','sum_daily_counts'),
                ('K_RSP_TICKETS_BY_CAT','SELECT date(created_at) d, category dim, COUNT(*) value FROM tickets WHERE team_id=''T_RSP'' GROUP BY 1,2','SELECT date(created_at) d, category dim, COUNT(*) value FROM tickets WHERE team_id=''T_RSP'' GROUP BY 1,2','sum_daily_counts'),
                ('K_CMP_TICKETS','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_CMP'' GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_CMP'' GROUP BY c.d','sum_daily_counts'),
                ('K_ENT_PIPELINE','SELECT c.d, COUNT(l.lead_id) value FROM cal c LEFT JOIN lead_fact l ON date(l.proposal_at) <= c.d AND (COALESCE(l.won_at,l.lost_at) IS NULL OR date(COALESCE(l.won_at,l.lost_at)) > c.d) GROUP BY c.d','SELECT c.d, COUNT(l.lead_id) value FROM cal c LEFT JOIN lead_fact l ON date(l.proposal_at) <= c.d AND (COALESCE(l.won_at,l.lost_at) IS NULL OR date(COALESCE(l.won_at,l.lost_at)) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_WH_BACKLOG','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN order_fact o ON o.paid_at <= c.d||'' 22:00:00'' AND (o.cancelled_at IS NULL OR o.cancelled_at > c.d||'' 22:00:00'') AND (o.picked_at IS NULL OR o.picked_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN order_fact o ON o.paid_at <= (c.d + time ''22:00:00'') AND (o.cancelled_at IS NULL OR o.cancelled_at > (c.d + time ''22:00:00'')) AND (o.picked_at IS NULL OR o.picked_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_SUP_BACKLOG','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.created_at <= c.d||'' 22:00:00'' AND (t.resolved_at IS NULL OR t.resolved_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.created_at <= (c.d + time ''22:00:00'') AND (t.resolved_at IS NULL OR t.resolved_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_RSP_BACKLOG','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_RSP'' AND t.created_at <= c.d||'' 22:00:00'' AND (t.first_response_at IS NULL OR t.first_response_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_RSP'' AND t.created_at <= (c.d + time ''22:00:00'') AND (t.first_response_at IS NULL OR t.first_response_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_CMP_BACKLOG','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_CMP'' AND t.created_at <= c.d||'' 22:00:00'' AND (t.resolved_at IS NULL OR t.resolved_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_CMP'' AND t.created_at <= (c.d + time ''22:00:00'') AND (t.resolved_at IS NULL OR t.resolved_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_ENT','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_ENT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_ENT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_DIG','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_DIG'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_DIG'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_MKT','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_MKT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_MKT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_WH','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_WH'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_WH'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_SHP','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_SHP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_SHP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_RSP','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_RSP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_RSP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_CMP','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_CMP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_CMP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot')
        ,
                ('K_WF3_SLA_7D','WITH cl AS (SELECT lead_id, COALESCE(won_at,lost_at) closed_at, ((julianday(first_contact_at)-julianday(created_at))*24<=24 AND (julianday(proposal_at)-julianday(qualified_at))*24<=120 AND (julianday(COALESCE(won_at,lost_at))-julianday(proposal_at))*24<=720) ok FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND(100.0*AVG(cl.ok),1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN date(c.d,''-6 day'') AND c.d GROUP BY c.d','WITH cl AS (SELECT lead_id, COALESCE(won_at,lost_at) closed_at, (((EXTRACT(EPOCH FROM (first_contact_at - created_at)) / 86400.0))*24<=24 AND ((EXTRACT(EPOCH FROM (proposal_at - qualified_at)) / 86400.0))*24<=120 AND ((EXTRACT(EPOCH FROM (COALESCE(won_at,lost_at) - proposal_at)) / 86400.0))*24<=720) ok FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND((100.0*AVG((cl.ok)::integer))::numeric, 1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN (c.d - 6) AND c.d GROUP BY c.d','registered_rolling_7d'),
                ('K_DIG_CPL_7D','WITH x AS (SELECT date d, SUM(spend_toman) s, SUM(leads) l FROM mkt_daily GROUP BY 1) SELECT c.d, ROUND(SUM(x.s)/NULLIF(SUM(x.l),0)/1000.0,0) value FROM cal c JOIN x ON x.d BETWEEN date(c.d,''-6 day'') AND c.d GROUP BY c.d','WITH x AS (SELECT date d, SUM(spend_toman) s, SUM(leads) l FROM mkt_daily GROUP BY 1) SELECT c.d, ROUND((SUM(x.s)/NULLIF(SUM(x.l),0)/1000.0)::numeric, 0) value FROM cal c JOIN x ON x.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d','registered_rolling_7d'),
                ('K_WH_DAMAGE_BY_CAT_7D','WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category=''کالای معیوب'' GROUP BY 1,2) SELECT c.d, dl.category dim, ROUND(100.0*COALESCE((SELECT SUM(n) FROM dm WHERE dm.category=dl.category AND dm.d BETWEEN date(c.d,''-6 day'') AND c.d),0) /SUM(dl.n),2) value FROM cal c JOIN dl ON dl.d BETWEEN date(c.d,''-6 day'') AND c.d GROUP BY c.d, dl.category','WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category=''کالای معیوب'' GROUP BY 1,2), delivered_window AS (SELECT c.d, dl.category, SUM(dl.n) n FROM cal c JOIN dl ON dl.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d, dl.category), damaged_window AS (SELECT c.d, dm.category, SUM(dm.n) n FROM cal c JOIN dm ON dm.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d, dm.category) SELECT dw.d, dw.category dim, ROUND((100.0 * COALESCE(mw.n,0) / dw.n)::numeric,2) value FROM delivered_window dw LEFT JOIN damaged_window mw USING(d, category)','registered_rolling_7d')
                ,('K_ENT_WINRATE_30D','WITH cl AS (SELECT COALESCE(won_at,lost_at) closed_at, won_at IS NOT NULL won FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND(100.0*AVG(cl.won),1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN date(c.d,''-29 day'') AND c.d GROUP BY c.d','WITH cl AS (SELECT COALESCE(won_at,lost_at) closed_at, won_at IS NOT NULL won FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND((100.0*AVG((cl.won)::integer))::numeric, 1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN (c.d - 29) AND c.d GROUP BY c.d','registered_rolling_30d')
            ), matched AS (
                SELECT q."Id" AS query_id,r.method
                FROM kpi.query_runs q
                JOIN kpi.definitions definition ON definition."Id"=q."DefinitionId"
                JOIN kpi.report_query_checks receipt ON receipt.query_id=q."Id"
                    AND receipt.result_hash=q."ResultHash"
                CROSS JOIN LATERAL kpi.read_scoped_report_definition(q."Id") d
                JOIN registered r ON r.kpi_id=d.kpi_id AND r.reference_sql=definition."ReferenceSql"
                    AND r.postgresql=definition."PostgreSql"
                WHERE q."SnapshotId"=p_snapshot AND d.scope_id=p_scope AND d.kpi_id=p_measure
                    AND q."Id"=ANY(p_queries)
                    AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
            )
            SELECT CASE WHEN cardinality(p_queries) BETWEEN 1 AND 40
                AND count(DISTINCT query_id)=cardinality(p_queries)
                AND count(DISTINCT method)=1 THEN min(method) END
            FROM matched
        $body$;
        REVOKE ALL ON FUNCTION kpi.read_scoped_dashboard_metric_history(text,text,text[],date,date,text,text,int),
            kpi.read_scoped_dashboard_period_revenue(text,text,text,text,date,date),
            kpi.record_long_period_population(text,text,jsonb),
            kpi.read_scoped_long_period_population(text,text,text,text,date,date,text,text) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_dashboard_metric_history(text,text,text[],date,date,text,text,int),
            kpi.read_scoped_dashboard_period_revenue(text,text,text,text,date,date),
            kpi.read_scoped_long_period_population(text,text,text,text,date,date,text,text) TO orgpilot_api;
        GRANT EXECUTE ON FUNCTION kpi.record_long_period_population(text,text,jsonb) TO orgpilot_worker;
        """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
        CREATE OR REPLACE FUNCTION kpi.read_scoped_period_aggregation(p_snapshot text,p_scope text,p_measure text,p_queries text[])
        RETURNS text LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog
        AS $body$
            WITH registered(kpi_id,reference_sql,postgresql,method) AS (VALUES
                ('K_ORG_ORDERS','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN orders o ON date(o.created_at)=c.d GROUP BY c.d','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN orders o ON date(o.created_at)=c.d GROUP BY c.d','sum_daily_counts'),
                ('K_DIG_LEADS','SELECT date d, SUM(leads) value FROM mkt_daily GROUP BY 1','SELECT date d, SUM(leads) value FROM mkt_daily GROUP BY 1','sum_daily_counts'),
                ('K_MKT_ORDERS','SELECT date(created_at) d, COUNT(*) value FROM orders WHERE channel=''marketplace'' GROUP BY 1','SELECT date(created_at) d, COUNT(*) value FROM orders WHERE channel=''marketplace'' GROUP BY 1','sum_daily_counts'),
                ('K_SUP_TICKETS','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d GROUP BY c.d','sum_daily_counts'),
                ('K_RSP_TICKETS','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_RSP'' GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_RSP'' GROUP BY c.d','sum_daily_counts'),
                ('K_RSP_TICKETS_BY_CAT','SELECT date(created_at) d, category dim, COUNT(*) value FROM tickets WHERE team_id=''T_RSP'' GROUP BY 1,2','SELECT date(created_at) d, category dim, COUNT(*) value FROM tickets WHERE team_id=''T_RSP'' GROUP BY 1,2','sum_daily_counts'),
                ('K_CMP_TICKETS','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_CMP'' GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id=''T_CMP'' GROUP BY c.d','sum_daily_counts'),
                ('K_ENT_PIPELINE','SELECT c.d, COUNT(l.lead_id) value FROM cal c LEFT JOIN lead_fact l ON date(l.proposal_at) <= c.d AND (COALESCE(l.won_at,l.lost_at) IS NULL OR date(COALESCE(l.won_at,l.lost_at)) > c.d) GROUP BY c.d','SELECT c.d, COUNT(l.lead_id) value FROM cal c LEFT JOIN lead_fact l ON date(l.proposal_at) <= c.d AND (COALESCE(l.won_at,l.lost_at) IS NULL OR date(COALESCE(l.won_at,l.lost_at)) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_WH_BACKLOG','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN order_fact o ON o.paid_at <= c.d||'' 22:00:00'' AND (o.cancelled_at IS NULL OR o.cancelled_at > c.d||'' 22:00:00'') AND (o.picked_at IS NULL OR o.picked_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN order_fact o ON o.paid_at <= (c.d + time ''22:00:00'') AND (o.cancelled_at IS NULL OR o.cancelled_at > (c.d + time ''22:00:00'')) AND (o.picked_at IS NULL OR o.picked_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_SUP_BACKLOG','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.created_at <= c.d||'' 22:00:00'' AND (t.resolved_at IS NULL OR t.resolved_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.created_at <= (c.d + time ''22:00:00'') AND (t.resolved_at IS NULL OR t.resolved_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_RSP_BACKLOG','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_RSP'' AND t.created_at <= c.d||'' 22:00:00'' AND (t.first_response_at IS NULL OR t.first_response_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_RSP'' AND t.created_at <= (c.d + time ''22:00:00'') AND (t.first_response_at IS NULL OR t.first_response_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_CMP_BACKLOG','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_CMP'' AND t.created_at <= c.d||'' 22:00:00'' AND (t.resolved_at IS NULL OR t.resolved_at > c.d||'' 22:00:00'') GROUP BY c.d','SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id=''T_CMP'' AND t.created_at <= (c.d + time ''22:00:00'') AND (t.resolved_at IS NULL OR t.resolved_at > (c.d + time ''22:00:00'')) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_ENT','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_ENT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_ENT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_DIG','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_DIG'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_DIG'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_MKT','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_MKT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_MKT'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_WH','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_WH'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_WH'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_SHP','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_SHP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_SHP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_RSP','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_RSP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_RSP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot'),
                ('K_TASK_OVERDUE_T_CMP','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_CMP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id=''T_CMP'' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d','period_end_snapshot')
        ,
                ('K_WF3_SLA_7D','WITH cl AS (SELECT lead_id, COALESCE(won_at,lost_at) closed_at, ((julianday(first_contact_at)-julianday(created_at))*24<=24 AND (julianday(proposal_at)-julianday(qualified_at))*24<=120 AND (julianday(COALESCE(won_at,lost_at))-julianday(proposal_at))*24<=720) ok FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND(100.0*AVG(cl.ok),1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN date(c.d,''-6 day'') AND c.d GROUP BY c.d','WITH cl AS (SELECT lead_id, COALESCE(won_at,lost_at) closed_at, (((EXTRACT(EPOCH FROM (first_contact_at - created_at)) / 86400.0))*24<=24 AND ((EXTRACT(EPOCH FROM (proposal_at - qualified_at)) / 86400.0))*24<=120 AND ((EXTRACT(EPOCH FROM (COALESCE(won_at,lost_at) - proposal_at)) / 86400.0))*24<=720) ok FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND((100.0*AVG((cl.ok)::integer))::numeric, 1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN (c.d - 6) AND c.d GROUP BY c.d','registered_rolling_7d'),
                ('K_DIG_CPL_7D','WITH x AS (SELECT date d, SUM(spend_toman) s, SUM(leads) l FROM mkt_daily GROUP BY 1) SELECT c.d, ROUND(SUM(x.s)/NULLIF(SUM(x.l),0)/1000.0,0) value FROM cal c JOIN x ON x.d BETWEEN date(c.d,''-6 day'') AND c.d GROUP BY c.d','WITH x AS (SELECT date d, SUM(spend_toman) s, SUM(leads) l FROM mkt_daily GROUP BY 1) SELECT c.d, ROUND((SUM(x.s)/NULLIF(SUM(x.l),0)/1000.0)::numeric, 0) value FROM cal c JOIN x ON x.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d','registered_rolling_7d'),
                ('K_WH_DAMAGE_BY_CAT_7D','WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category=''کالای معیوب'' GROUP BY 1,2) SELECT c.d, dl.category dim, ROUND(100.0*COALESCE((SELECT SUM(n) FROM dm WHERE dm.category=dl.category AND dm.d BETWEEN date(c.d,''-6 day'') AND c.d),0) /SUM(dl.n),2) value FROM cal c JOIN dl ON dl.d BETWEEN date(c.d,''-6 day'') AND c.d GROUP BY c.d, dl.category','WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category=''کالای معیوب'' GROUP BY 1,2), delivered_window AS (SELECT c.d, dl.category, SUM(dl.n) n FROM cal c JOIN dl ON dl.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d, dl.category), damaged_window AS (SELECT c.d, dm.category, SUM(dm.n) n FROM cal c JOIN dm ON dm.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d, dm.category) SELECT dw.d, dw.category dim, ROUND((100.0 * COALESCE(mw.n,0) / dw.n)::numeric,2) value FROM delivered_window dw LEFT JOIN damaged_window mw USING(d, category)','registered_rolling_7d')
            ), matched AS (
                SELECT q."Id" AS query_id,r.method
                FROM kpi.query_runs q
                JOIN kpi.definitions definition ON definition."Id"=q."DefinitionId"
                JOIN kpi.report_query_checks receipt ON receipt.query_id=q."Id"
                    AND receipt.result_hash=q."ResultHash"
                CROSS JOIN LATERAL kpi.read_scoped_report_definition(q."Id") d
                JOIN registered r ON r.kpi_id=d.kpi_id AND r.reference_sql=definition."ReferenceSql"
                    AND r.postgresql=definition."PostgreSql"
                WHERE q."SnapshotId"=p_snapshot AND d.scope_id=p_scope AND d.kpi_id=p_measure
                    AND q."Id"=ANY(p_queries)
                    AND scoped_evidence.has_grant(p_snapshot,'metrics','monitor-performance',p_scope)
            )
            SELECT CASE WHEN cardinality(p_queries) BETWEEN 1 AND 40
                AND count(DISTINCT query_id)=cardinality(p_queries)
                AND count(DISTINCT method)=1 THEN min(method) END
            FROM matched
        $body$;
        DROP FUNCTION kpi.read_scoped_long_period_population(text,text,text,text,date,date,text,text);
        DROP FUNCTION kpi.record_long_period_population(text,text,jsonb);
        DROP FUNCTION kpi.read_scoped_dashboard_period_revenue(text,text,text,text,date,date);
        DROP FUNCTION kpi.read_scoped_dashboard_metric_history(text,text,text[],date,date,text,text,int);
        """);
        migrationBuilder.DropTable(name: "long_period_population", schema: "kpi");
    }

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => BuildModel(modelBuilder);

    internal static void BuildModel(ModelBuilder modelBuilder)
    {
        ScopedPeriodPopulation.BuildModel(modelBuilder);
        modelBuilder.Entity("OrgPilot.BackgroundWorker.Persistence.Models.StoredLongPeriodPopulationRow", entity =>
        {
            entity.ToTable("long_period_population", "kpi");
            entity.Property<string>("QueryId").HasColumnName("query_id")
                .HasColumnType("character varying(64)").HasMaxLength(64).ValueGeneratedNever();
            entity.Property<string>("ResultHash").HasColumnName("result_hash").HasColumnType("text").IsRequired();
            entity.Property<string>("Values").HasColumnName("values_json").HasColumnType("jsonb").IsRequired();
            entity.HasKey("QueryId").HasName("long_period_population_pkey");
            entity.HasOne("OrgPilot.BackgroundWorker.Persistence.StoredKpiRun", null).WithOne()
                .HasForeignKey("OrgPilot.BackgroundWorker.Persistence.Models.StoredLongPeriodPopulationRow", "QueryId")
                .OnDelete(DeleteBehavior.NoAction).IsRequired().HasConstraintName("long_period_population_query_id_fkey");
        });
    }
}
