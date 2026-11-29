namespace OrgPilot.BackgroundWorker.Modules.Kpi;

public enum KpiWindow
{
    Day, Rolling7, Rolling30, MonthToDate, History
}

public sealed record BaselineTranslation(string ReferenceSql, string PostgreSql, string[] Dependencies, KpiWindow Window);

// Exact reference SQL is checked before using a translation. No runtime translation of arbitrary input.
public static class BaselineKpiSql
{
    public static IReadOnlyDictionary<string, BaselineTranslation> Definitions
    {
        get;
    } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, BaselineTranslation>(
        new Dictionary<string, BaselineTranslation>(StringComparer.Ordinal)
        {
            ["K_ORG_NET_REV"] = new("SELECT d, ROUND((b2c+b2b)/1e6,1) value FROM revenue_daily",
            "SELECT d, ROUND(((b2c+b2b)/1e6)::numeric, 1) value FROM revenue_daily", ["crm_lead_events", "crm_leads", "order_events", "orders"], KpiWindow.Day),
            ["K_ORG_REV_MTD_ATTAIN"] = new("WITH m AS (SELECT c.d, c.jmonth, c.day_in_month, c.mdays, SUM(r.b2c + r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d) cum FROM cal c JOIN revenue_daily r USING(d)) SELECT m.d, ROUND(100.0*m.cum/(t.target_million_toman*1e6*m.day_in_month/m.mdays),1) value FROM m JOIN monthly_targets t ON t.jmonth=m.jmonth AND t.scope='ORG'",
            "WITH m AS (SELECT c.d, c.jmonth, c.day_in_month, c.mdays, SUM(r.b2c + r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d) cum FROM cal c JOIN revenue_daily r USING(d)) SELECT m.d, ROUND((100.0*m.cum/NULLIF(t.target_million_toman*1e6*m.day_in_month/m.mdays,0))::numeric, 1) value FROM m JOIN monthly_targets t ON t.jmonth=m.jmonth AND t.scope='ORG'", ["crm_lead_events", "crm_leads", "order_events", "orders"], KpiWindow.MonthToDate),
            ["K_ORG_ONTIME"] = new("SELECT date(delivered_at) d, ROUND(100.0*AVG(delivered_at<=promised_by),1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1",
            "SELECT date(delivered_at) d, ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_ORG_CSAT"] = new("SELECT date(answered_at) d, ROUND(AVG(score),2) value FROM csat GROUP BY 1",
            "SELECT date(answered_at) d, ROUND((AVG(score))::numeric, 2) value FROM csat GROUP BY 1", ["csat"], KpiWindow.Day),
            ["K_ORG_FRT_MED"] = new("SELECT date(first_response_at) d, ROUND(median((julianday(first_response_at)-julianday(created_at))*24),2) value FROM ticket_fact WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1",
            "SELECT date(first_response_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (first_response_at - created_at)) / 86400.0))*24))::numeric, 2) value FROM ticket_fact WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_ORG_ORDERS"] = new("SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN orders o ON date(o.created_at)=c.d GROUP BY c.d",
            "SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN orders o ON date(o.created_at)=c.d GROUP BY c.d", ["orders"], KpiWindow.Day),
            ["K_WF1_SLA"] = new("SELECT date(delivered_at) d, ROUND(100.0*AVG((julianday(paid_at)-julianday(created_at))*24<=1 AND (julianday(picked_at)-julianday(paid_at))*24<=12 AND (julianday(handed_over_at)-julianday(picked_at))*24<=6 AND delivered_at<=promised_by),1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1",
            "SELECT date(delivered_at) d, ROUND((100.0*AVG((((EXTRACT(JULIAN FROM paid_at) - 0.5)::double precision - (EXTRACT(JULIAN FROM created_at) - 0.5)::double precision)*24.0<=1 AND ((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24<=12 AND ((EXTRACT(EPOCH FROM (handed_over_at - picked_at)) / 86400.0))*24<=6 AND delivered_at<=promised_by)::integer))::numeric, 1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_WF2_SLA"] = new("SELECT date(resolved_at) d, ROUND(100.0*AVG((julianday(resolved_at)-julianday(created_at))*24<=48),1) value FROM ticket_fact WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1",
            "SELECT date(resolved_at) d, ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (resolved_at - created_at)) / 86400.0))*24<=48)::integer))::numeric, 1) value FROM ticket_fact WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_WF3_SLA_7D"] = new("WITH cl AS (SELECT lead_id, COALESCE(won_at,lost_at) closed_at, ((julianday(first_contact_at)-julianday(created_at))*24<=24 AND (julianday(proposal_at)-julianday(qualified_at))*24<=120 AND (julianday(COALESCE(won_at,lost_at))-julianday(proposal_at))*24<=720) ok FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND(100.0*AVG(cl.ok),1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN date(c.d,'-6 day') AND c.d GROUP BY c.d",
            "WITH cl AS (SELECT lead_id, COALESCE(won_at,lost_at) closed_at, (((EXTRACT(EPOCH FROM (first_contact_at - created_at)) / 86400.0))*24<=24 AND ((EXTRACT(EPOCH FROM (proposal_at - qualified_at)) / 86400.0))*24<=120 AND ((EXTRACT(EPOCH FROM (COALESCE(won_at,lost_at) - proposal_at)) / 86400.0))*24<=720) ok FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND((100.0*AVG((cl.ok)::integer))::numeric, 1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN (c.d - 6) AND c.d GROUP BY c.d", ["crm_lead_events", "crm_leads"], KpiWindow.Rolling7),
            ["K_SAL_B2C_REV"] = new("SELECT d, ROUND(b2c/1e6,1) value FROM revenue_daily",
            "SELECT d, ROUND((b2c/1e6)::numeric, 1) value FROM revenue_daily", ["order_events", "orders"], KpiWindow.Day),
            ["K_SAL_CONV"] = new("SELECT s.d, ROUND(100.0*o.n/s.n,2) value FROM (SELECT date d, SUM(sessions) n FROM web_sessions GROUP BY 1) s JOIN (SELECT date(created_at) d, COUNT(*) n FROM orders GROUP BY 1) o USING(d)",
            "SELECT s.d, ROUND((100.0*o.n/NULLIF(s.n,0))::numeric, 2) value FROM (SELECT date d, SUM(sessions) n FROM web_sessions GROUP BY 1) s JOIN (SELECT date(created_at) d, COUNT(*) n FROM orders GROUP BY 1) o USING(d)", ["orders", "web_sessions"], KpiWindow.Day),
            ["K_SAL_PAYFAIL"] = new("SELECT date(created_at) d, ROUND(100.0*AVG(failed_at IS NOT NULL),2) value FROM order_fact GROUP BY 1",
            "SELECT date(created_at) d, ROUND((100.0*AVG((failed_at IS NOT NULL)::integer))::numeric, 2) value FROM order_fact GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_SAL_PAYFAIL_BY_CH"] = new("SELECT date(created_at) d, channel dim, ROUND(100.0*AVG(failed_at IS NOT NULL),2) value FROM order_fact GROUP BY 1,2",
            "SELECT date(created_at) d, channel dim, ROUND((100.0*AVG((failed_at IS NOT NULL)::integer))::numeric, 2) value FROM order_fact GROUP BY 1,2", ["order_events", "orders"], KpiWindow.Day),
            ["K_ENT_FC_SLA"] = new("SELECT date(first_contact_at) d, ROUND(100.0*AVG((julianday(first_contact_at)-julianday(created_at))*24<=24),1) value FROM lead_fact WHERE first_contact_at IS NOT NULL GROUP BY 1",
            "SELECT date(first_contact_at) d, ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (first_contact_at - created_at)) / 86400.0))*24<=24)::integer))::numeric, 1) value FROM lead_fact WHERE first_contact_at IS NOT NULL GROUP BY 1", ["crm_lead_events", "crm_leads"], KpiWindow.Day),
            ["K_ENT_WINRATE_30D"] = new("WITH cl AS (SELECT COALESCE(won_at,lost_at) closed_at, won_at IS NOT NULL won FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND(100.0*AVG(cl.won),1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN date(c.d,'-29 day') AND c.d GROUP BY c.d",
            "WITH cl AS (SELECT COALESCE(won_at,lost_at) closed_at, won_at IS NOT NULL won FROM lead_fact WHERE COALESCE(won_at,lost_at) IS NOT NULL) SELECT c.d, ROUND((100.0*AVG((cl.won)::integer))::numeric, 1) value FROM cal c JOIN cl ON date(cl.closed_at) BETWEEN (c.d - 29) AND c.d GROUP BY c.d", ["crm_lead_events", "crm_leads"], KpiWindow.Rolling30),
            ["K_ENT_PIPELINE"] = new("SELECT c.d, COUNT(l.lead_id) value FROM cal c LEFT JOIN lead_fact l ON date(l.proposal_at) <= c.d AND (COALESCE(l.won_at,l.lost_at) IS NULL OR date(COALESCE(l.won_at,l.lost_at)) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(l.lead_id) value FROM cal c LEFT JOIN lead_fact l ON date(l.proposal_at) <= c.d AND (COALESCE(l.won_at,l.lost_at) IS NULL OR date(COALESCE(l.won_at,l.lost_at)) > c.d) GROUP BY c.d", ["crm_lead_events", "crm_leads"], KpiWindow.History),
            ["K_ENT_CONTRACT_MTD"] = new("SELECT c.d, ROUND(SUM(r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d)/1e6,1) value FROM cal c JOIN revenue_daily r USING(d)",
            "SELECT c.d, ROUND((SUM(r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d)/1e6)::numeric, 1) value FROM cal c JOIN revenue_daily r USING(d)", ["crm_lead_events", "crm_leads"], KpiWindow.MonthToDate),
            ["K_TASK_OVERDUE_T_ENT"] = new("SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_ENT' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_ENT' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d", ["task_events", "tasks"], KpiWindow.History),
            ["K_DIG_LEADS"] = new("SELECT date d, SUM(leads) value FROM mkt_daily GROUP BY 1",
            "SELECT date d, SUM(leads) value FROM mkt_daily GROUP BY 1", ["mkt_daily"], KpiWindow.Day),
            ["K_DIG_CPL_7D"] = new("WITH x AS (SELECT date d, SUM(spend_toman) s, SUM(leads) l FROM mkt_daily GROUP BY 1) SELECT c.d, ROUND(SUM(x.s)/NULLIF(SUM(x.l),0)/1000.0,0) value FROM cal c JOIN x ON x.d BETWEEN date(c.d,'-6 day') AND c.d GROUP BY c.d",
            "WITH x AS (SELECT date d, SUM(spend_toman) s, SUM(leads) l FROM mkt_daily GROUP BY 1) SELECT c.d, ROUND((SUM(x.s)/NULLIF(SUM(x.l),0)/1000.0)::numeric, 0) value FROM cal c JOIN x ON x.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d", ["mkt_daily"], KpiWindow.Rolling7),
            ["K_DIG_SPEND"] = new("SELECT date d, ROUND(SUM(spend_toman)/1e6,1) value FROM mkt_daily GROUP BY 1",
            "SELECT date d, ROUND((SUM(spend_toman)/1e6)::numeric, 1) value FROM mkt_daily GROUP BY 1", ["mkt_daily"], KpiWindow.Day),
            ["K_TASK_OVERDUE_T_DIG"] = new("SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_DIG' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_DIG' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d", ["task_events", "tasks"], KpiWindow.History),
            ["K_MKT_ORDERS"] = new("SELECT date(created_at) d, COUNT(*) value FROM orders WHERE channel='marketplace' GROUP BY 1",
            "SELECT date(created_at) d, COUNT(*) value FROM orders WHERE channel='marketplace' GROUP BY 1", ["orders"], KpiWindow.Day),
            ["K_MKT_REV"] = new("SELECT d, ROUND(marketplace/1e6,1) value FROM revenue_daily WHERE marketplace<>0",
            "SELECT d, ROUND((marketplace/1e6)::numeric, 1) value FROM revenue_daily WHERE marketplace<>0", ["order_events", "orders"], KpiWindow.Day),
            ["K_TASK_OVERDUE_T_MKT"] = new("SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_MKT' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_MKT' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d", ["task_events", "tasks"], KpiWindow.History),
            ["K_OPS_ONTIME"] = new("SELECT date(delivered_at) d, ROUND(100.0*AVG(delivered_at<=promised_by),1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1",
            "SELECT date(delivered_at) d, ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_OPS_PICK_MED"] = new("SELECT date(picked_at) d, ROUND(median((julianday(picked_at)-julianday(paid_at))*24),2) value FROM order_fact WHERE picked_at IS NOT NULL GROUP BY 1",
            "SELECT date(picked_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24))::numeric, 2) value FROM order_fact WHERE picked_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_WH_PICK_MED"] = new("SELECT date(picked_at) d, ROUND(median((julianday(picked_at)-julianday(paid_at))*24),2) value FROM order_fact WHERE picked_at IS NOT NULL GROUP BY 1",
            "SELECT date(picked_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24))::numeric, 2) value FROM order_fact WHERE picked_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_WH_PICK_12H_PCT"] = new("SELECT date(picked_at) d, ROUND(100.0*AVG((julianday(picked_at)-julianday(paid_at))*24<=12),1) value FROM order_fact WHERE picked_at IS NOT NULL GROUP BY 1",
            "SELECT date(picked_at) d, ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24<=12)::integer))::numeric, 1) value FROM order_fact WHERE picked_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_WH_BACKLOG"] = new("SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN order_fact o ON o.paid_at <= c.d||' 22:00:00' AND (o.cancelled_at IS NULL OR o.cancelled_at > c.d||' 22:00:00') AND (o.picked_at IS NULL OR o.picked_at > c.d||' 22:00:00') GROUP BY c.d",
            "SELECT c.d, COUNT(o.order_id) value FROM cal c LEFT JOIN order_fact o ON o.paid_at <= (c.d + time '22:00:00') AND (o.cancelled_at IS NULL OR o.cancelled_at > (c.d + time '22:00:00')) AND (o.picked_at IS NULL OR o.picked_at > (c.d + time '22:00:00')) GROUP BY c.d", ["order_events", "orders"], KpiWindow.History),
            ["K_WH_DAMAGE_RATE"] = new("SELECT c.d, ROUND(100.0*COALESCE(t.n,0)/o.n,2) value FROM cal c JOIN (SELECT date(delivered_at) d, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1) o ON o.d=c.d LEFT JOIN (SELECT date(created_at) d, COUNT(*) n FROM tickets WHERE category='کالای معیوب' GROUP BY 1) t ON t.d=c.d",
            "SELECT c.d, ROUND((100.0*COALESCE(t.n,0)/o.n)::numeric, 2) value FROM cal c JOIN (SELECT date(delivered_at) d, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1) o ON o.d=c.d LEFT JOIN (SELECT date(created_at) d, COUNT(*) n FROM tickets WHERE category='کالای معیوب' GROUP BY 1) t ON t.d=c.d", ["order_events", "orders", "tickets"], KpiWindow.Day),
            ["K_WH_DAMAGE_BY_CAT_7D"] = new("WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category='کالای معیوب' GROUP BY 1,2) SELECT c.d, dl.category dim, ROUND(100.0*COALESCE((SELECT SUM(n) FROM dm WHERE dm.category=dl.category AND dm.d BETWEEN date(c.d,'-6 day') AND c.d),0) /SUM(dl.n),2) value FROM cal c JOIN dl ON dl.d BETWEEN date(c.d,'-6 day') AND c.d GROUP BY c.d, dl.category",
            "WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category='کالای معیوب' GROUP BY 1,2), delivered_window AS (SELECT c.d, dl.category, SUM(dl.n) n FROM cal c JOIN dl ON dl.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d, dl.category), damaged_window AS (SELECT c.d, dm.category, SUM(dm.n) n FROM cal c JOIN dm ON dm.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d, dm.category) SELECT dw.d, dw.category dim, ROUND((100.0 * COALESCE(mw.n,0) / dw.n)::numeric,2) value FROM delivered_window dw LEFT JOIN damaged_window mw USING(d, category)", ["order_events", "orders", "tickets"], KpiWindow.Rolling7),
            ["K_WH_INSPECT_MED"] = new("SELECT date(inspected_at) d, ROUND(median((julianday(inspected_at)-julianday(first_response_at))*24),2) value FROM ticket_fact WHERE inspected_at IS NOT NULL GROUP BY 1",
            "SELECT date(inspected_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (inspected_at - first_response_at)) / 86400.0))*24))::numeric, 2) value FROM ticket_fact WHERE inspected_at IS NOT NULL GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_TASK_OVERDUE_T_WH"] = new("SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_WH' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_WH' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d", ["task_events", "tasks"], KpiWindow.History),
            ["K_SHP_HANDOVER_MED"] = new("SELECT date(handed_over_at) d, ROUND(median((julianday(handed_over_at)-julianday(picked_at))*24),2) value FROM order_fact WHERE handed_over_at IS NOT NULL GROUP BY 1",
            "SELECT date(handed_over_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (handed_over_at - picked_at)) / 86400.0))*24))::numeric, 2) value FROM order_fact WHERE handed_over_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_SHP_ONTIME"] = new("SELECT date(delivered_at) d, ROUND(100.0*AVG(delivered_at<=promised_by),1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1",
            "SELECT date(delivered_at) d, ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_SHP_ONTIME_BY_CITY"] = new("SELECT date(delivered_at) d, city dim, ROUND(100.0*AVG(delivered_at<=promised_by),1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2",
            "SELECT date(delivered_at) d, city dim, ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2", ["order_events", "orders"], KpiWindow.Day),
            ["K_SHP_DELIV_DAYS_MED"] = new("SELECT date(delivered_at) d, ROUND(median((julianday(delivered_at)-julianday(paid_at))*24)/24,2) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1",
            "SELECT date(delivered_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (delivered_at - paid_at)) / 86400.0))*24)/24)::numeric, 2) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_TASK_OVERDUE_T_SHP"] = new("SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_SHP' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_SHP' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d", ["task_events", "tasks"], KpiWindow.History),
            ["K_SUP_FRT_MED"] = new("SELECT date(first_response_at) d, ROUND(median((julianday(first_response_at)-julianday(created_at))*24),2) value FROM ticket_fact WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1",
            "SELECT date(first_response_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (first_response_at - created_at)) / 86400.0))*24))::numeric, 2) value FROM ticket_fact WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_SUP_CSAT"] = new("SELECT date(answered_at) d, ROUND(AVG(score),2) value FROM csat GROUP BY 1",
            "SELECT date(answered_at) d, ROUND((AVG(score))::numeric, 2) value FROM csat GROUP BY 1", ["csat"], KpiWindow.Day),
            ["K_SUP_TICKETS"] = new("SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d GROUP BY c.d",
            "SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d GROUP BY c.d", ["tickets"], KpiWindow.Day),
            ["K_SUP_BACKLOG"] = new("SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.created_at <= c.d||' 22:00:00' AND (t.resolved_at IS NULL OR t.resolved_at > c.d||' 22:00:00') GROUP BY c.d",
            "SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.created_at <= (c.d + time '22:00:00') AND (t.resolved_at IS NULL OR t.resolved_at > (c.d + time '22:00:00')) GROUP BY c.d", ["ticket_events", "tickets"], KpiWindow.History),
            ["K_RSP_FRT_MED"] = new("SELECT date(first_response_at) d, ROUND(median((julianday(first_response_at)-julianday(created_at))*24),2) value FROM ticket_fact WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1",
            "SELECT date(first_response_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (first_response_at - created_at)) / 86400.0))*24))::numeric, 2) value FROM ticket_fact WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_RSP_FRT_2H_PCT"] = new("SELECT date(first_response_at) d, ROUND(100.0*AVG((julianday(first_response_at)-julianday(created_at))*24<=2),1) value FROM ticket_fact WHERE team_id='T_RSP' AND first_response_at IS NOT NULL GROUP BY 1",
            // Match SQLite's separately rounded binary64 Julian days before comparing the threshold.
            // PostgreSQL JULIAN starts at midnight; SQLite's Julian day starts at noon.
            // Fix line endings so the definition hash is identical on Windows and Linux.
            """
            SELECT date(first_response_at) d,
              ROUND(100.0 * AVG((
                ((EXTRACT(JULIAN FROM first_response_at) - 0.5)::double precision
                  - (EXTRACT(JULIAN FROM created_at) - 0.5)::double precision) * 24.0 <= 2
              )::integer), 1) value
            FROM ticket_fact WHERE team_id='T_RSP' AND first_response_at IS NOT NULL GROUP BY 1
            """.ReplaceLineEndings("\r\n"), ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_RSP_TICKETS"] = new("SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id='T_RSP' GROUP BY c.d",
            "SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id='T_RSP' GROUP BY c.d", ["tickets"], KpiWindow.Day),
            ["K_RSP_TICKETS_BY_CAT"] = new("SELECT date(created_at) d, category dim, COUNT(*) value FROM tickets WHERE team_id='T_RSP' GROUP BY 1,2",
            "SELECT date(created_at) d, category dim, COUNT(*) value FROM tickets WHERE team_id='T_RSP' GROUP BY 1,2", ["tickets"], KpiWindow.Day),
            ["K_RSP_BACKLOG"] = new("SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id='T_RSP' AND t.created_at <= c.d||' 22:00:00' AND (t.first_response_at IS NULL OR t.first_response_at > c.d||' 22:00:00') GROUP BY c.d",
            "SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id='T_RSP' AND t.created_at <= (c.d + time '22:00:00') AND (t.first_response_at IS NULL OR t.first_response_at > (c.d + time '22:00:00')) GROUP BY c.d", ["ticket_events", "tickets"], KpiWindow.History),
            ["K_RSP_CSAT"] = new("SELECT date(answered_at) d, ROUND(AVG(score),2) value FROM csat JOIN tickets t USING(ticket_id) WHERE t.team_id='T_RSP' GROUP BY 1",
            "SELECT date(answered_at) d, ROUND((AVG(score))::numeric, 2) value FROM csat JOIN tickets t USING(ticket_id) WHERE t.team_id='T_RSP' GROUP BY 1", ["csat", "tickets"], KpiWindow.Day),
            ["K_TASK_OVERDUE_T_RSP"] = new("SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_RSP' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_RSP' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d", ["task_events", "tasks"], KpiWindow.History),
            ["K_CMP_RES_48H_PCT"] = new("SELECT date(resolved_at) d, ROUND(100.0*AVG((julianday(resolved_at)-julianday(created_at))*24<=48),1) value FROM ticket_fact WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1",
            "SELECT date(resolved_at) d, ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (resolved_at - created_at)) / 86400.0))*24<=48)::integer))::numeric, 1) value FROM ticket_fact WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_CMP_RES_MED"] = new("SELECT date(resolved_at) d, ROUND(median((julianday(resolved_at)-julianday(created_at))*24),2) value FROM ticket_fact WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1",
            "SELECT date(resolved_at) d, ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (resolved_at - created_at)) / 86400.0))*24))::numeric, 2) value FROM ticket_fact WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_CMP_TICKETS"] = new("SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id='T_CMP' GROUP BY c.d",
            "SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN tickets t ON date(t.created_at)=c.d AND t.team_id='T_CMP' GROUP BY c.d", ["tickets"], KpiWindow.Day),
            ["K_CMP_BACKLOG"] = new("SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id='T_CMP' AND t.created_at <= c.d||' 22:00:00' AND (t.resolved_at IS NULL OR t.resolved_at > c.d||' 22:00:00') GROUP BY c.d",
            "SELECT c.d, COUNT(t.ticket_id) value FROM cal c LEFT JOIN ticket_fact t ON t.team_id='T_CMP' AND t.created_at <= (c.d + time '22:00:00') AND (t.resolved_at IS NULL OR t.resolved_at > (c.d + time '22:00:00')) GROUP BY c.d", ["ticket_events", "tickets"], KpiWindow.History),
            ["K_TASK_OVERDUE_T_CMP"] = new("SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_CMP' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d",
            "SELECT c.d, COUNT(t.task_id) value FROM cal c LEFT JOIN task_fact t ON t.team_id='T_CMP' AND t.due_date < c.d AND date(t.created_at) <= c.d AND (t.done_at IS NULL OR date(t.done_at) > c.d) GROUP BY c.d", ["task_events", "tasks"], KpiWindow.History),
        });

    // Historical definitions still require a receipt for the exact registered version.
    private static readonly IReadOnlyDictionary<string, BaselineTranslation> Previous =
        new Dictionary<string, BaselineTranslation>(StringComparer.Ordinal)
        {
            ["K_WF1_SLA"] = new("SELECT date(delivered_at) d, ROUND(100.0*AVG((julianday(paid_at)-julianday(created_at))*24<=1 AND (julianday(picked_at)-julianday(paid_at))*24<=12 AND (julianday(handed_over_at)-julianday(picked_at))*24<=6 AND delivered_at<=promised_by),1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1",
                "SELECT date(delivered_at) d, ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (paid_at - created_at)) / 86400.0))*24<=1 AND ((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24<=12 AND ((EXTRACT(EPOCH FROM (handed_over_at - picked_at)) / 86400.0))*24<=6 AND delivered_at<=promised_by)::integer))::numeric, 1) value FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1", ["order_events", "orders"], KpiWindow.Day),
            ["K_SAL_CONV"] = new("SELECT s.d, ROUND(100.0*o.n/s.n,2) value FROM (SELECT date d, SUM(sessions) n FROM web_sessions GROUP BY 1) s JOIN (SELECT date(created_at) d, COUNT(*) n FROM orders GROUP BY 1) o USING(d)",
                "SELECT s.d, ROUND((100.0*o.n/s.n)::numeric, 2) value FROM (SELECT date d, SUM(sessions) n FROM web_sessions GROUP BY 1) s JOIN (SELECT date(created_at) d, COUNT(*) n FROM orders GROUP BY 1) o USING(d)", ["orders", "web_sessions"], KpiWindow.Day),
            ["K_ORG_REV_MTD_ATTAIN"] = new("WITH m AS (SELECT c.d, c.jmonth, c.day_in_month, c.mdays, SUM(r.b2c + r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d) cum FROM cal c JOIN revenue_daily r USING(d)) SELECT m.d, ROUND(100.0*m.cum/(t.target_million_toman*1e6*m.day_in_month/m.mdays),1) value FROM m JOIN monthly_targets t ON t.jmonth=m.jmonth AND t.scope='ORG'",
                "WITH m AS (SELECT c.d, c.jmonth, c.day_in_month, c.mdays, SUM(r.b2c + r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d) cum FROM cal c JOIN revenue_daily r USING(d)) SELECT m.d, ROUND((100.0*m.cum/(t.target_million_toman*1e6*m.day_in_month/m.mdays))::numeric, 1) value FROM m JOIN monthly_targets t ON t.jmonth=m.jmonth AND t.scope='ORG'", ["crm_lead_events", "crm_leads", "order_events", "orders"], KpiWindow.MonthToDate),
            ["K_WH_DAMAGE_BY_CAT_7D"] = new("WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category='کالای معیوب' GROUP BY 1,2) SELECT c.d, dl.category dim, ROUND(100.0*COALESCE((SELECT SUM(n) FROM dm WHERE dm.category=dl.category AND dm.d BETWEEN date(c.d,'-6 day') AND c.d),0) /SUM(dl.n),2) value FROM cal c JOIN dl ON dl.d BETWEEN date(c.d,'-6 day') AND c.d GROUP BY c.d, dl.category",
                "WITH dl AS (SELECT date(delivered_at) d, category, COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1,2), dm AS (SELECT date(t.created_at) d, o.category, COUNT(*) n FROM tickets t JOIN orders o USING(order_id) WHERE t.category='کالای معیوب' GROUP BY 1,2) SELECT c.d, dl.category dim, ROUND((100.0*COALESCE((SELECT SUM(n) FROM dm WHERE dm.category=dl.category AND dm.d BETWEEN (c.d - 6) AND c.d),0) /SUM(dl.n))::numeric, 2) value FROM cal c JOIN dl ON dl.d BETWEEN (c.d - 6) AND c.d GROUP BY c.d, dl.category", ["order_events", "orders", "tickets"], KpiWindow.Rolling7),
            ["K_RSP_FRT_2H_PCT"] = new("SELECT date(first_response_at) d, ROUND(100.0*AVG((julianday(first_response_at)-julianday(created_at))*24<=2),1) value FROM ticket_fact WHERE team_id='T_RSP' AND first_response_at IS NOT NULL GROUP BY 1",
                "SELECT date(first_response_at) d, ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (first_response_at - created_at)) / 86400.0))*24<=2)::integer))::numeric, 1) value FROM ticket_fact WHERE team_id='T_RSP' AND first_response_at IS NOT NULL GROUP BY 1", ["ticket_events", "tickets"], KpiWindow.Day),
            ["K_SAL_B2C_REV"] = new("SELECT d, ROUND(b2c/1e6,1) value FROM revenue_daily",
                "SELECT d, ROUND((b2c/1e6)::numeric, 1) value FROM revenue_daily", ["crm_lead_events", "crm_leads", "order_events", "orders"], KpiWindow.Day),
            ["K_ENT_CONTRACT_MTD"] = new("SELECT c.d, ROUND(SUM(r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d)/1e6,1) value FROM cal c JOIN revenue_daily r USING(d)",
                "SELECT c.d, ROUND((SUM(r.b2b) OVER (PARTITION BY c.jmonth ORDER BY c.d)/1e6)::numeric, 1) value FROM cal c JOIN revenue_daily r USING(d)", ["crm_lead_events", "crm_leads", "order_events", "orders"], KpiWindow.MonthToDate),
            ["K_MKT_REV"] = new("SELECT d, ROUND(marketplace/1e6,1) value FROM revenue_daily WHERE marketplace<>0",
                "SELECT d, ROUND((marketplace/1e6)::numeric, 1) value FROM revenue_daily WHERE marketplace<>0", ["crm_lead_events", "crm_leads", "order_events", "orders"], KpiWindow.Day),
        };

    public static bool IsKnown(KpiDefinition definition) =>
        Matches(Definitions, definition) || Matches(Previous, definition);

    private static bool Matches(IReadOnlyDictionary<string, BaselineTranslation> versions, KpiDefinition definition) =>
        versions.TryGetValue(definition.KpiId, out var translation) &&
        definition.ReferenceSql == translation.ReferenceSql &&
        definition.PostgreSql == translation.PostgreSql &&
        definition.Window == translation.Window &&
        definition.Dependencies.SequenceEqual(translation.Dependencies, StringComparer.Ordinal);
}
