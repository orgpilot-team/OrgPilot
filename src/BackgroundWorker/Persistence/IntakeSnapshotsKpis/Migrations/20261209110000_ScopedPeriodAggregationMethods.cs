using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace OrgPilot.BackgroundWorker.Persistence.Migrations;

// SQL-only scoped metadata port, preserving the existing query and evidence receipt schemas.
// This deliberately binds each permitted aggregation to exact registered reference and translated SQL.
[DbContext(typeof(SnapshotKpiDbContext))]
[Migration("20261209110000_ScopedPeriodAggregationMethods")]
public sealed class ScopedPeriodAggregationMethods : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION kpi.read_scoped_period_aggregation(p_snapshot text,p_scope text,p_measure text,p_queries text[])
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
        REVOKE ALL ON FUNCTION kpi.read_scoped_period_aggregation(text,text,text,text[]) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION kpi.read_scoped_period_aggregation(text,text,text,text[]) TO orgpilot_api;
        """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP FUNCTION kpi.read_scoped_period_aggregation(text,text,text,text[]);");
}
