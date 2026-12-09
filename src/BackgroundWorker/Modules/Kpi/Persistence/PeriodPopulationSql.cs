namespace OrgPilot.BackgroundWorker.Modules.Kpi;

// Reviewed translations of the current registered daily queries. The input remains the
// immutable Worker projection. Only aggregates, never members or individual observations,
// are persisted. Revalidate each one-day result against the registered daily run.
public static class PeriodPopulationSql
{
    public static bool SupportsMonthToDate(KpiDefinition definition) =>
        definition.Window == KpiWindow.MonthToDate && definition.Dimension is null &&
        definition.KpiId is "K_ORG_REV_MTD_ATTAIN" or "K_ENT_CONTRACT_MTD" &&
        BaselineKpiSql.IsKnown(definition) &&
        BaselineKpiSql.Definitions.TryGetValue(definition.KpiId, out var current) &&
        definition.PostgreSql == current.PostgreSql;

    // The calendar is the archived, snapshot-pinned Jalali calendar, not Gregorian
    // month arithmetic. A cumulative observation is a period result only if
    // the complete selected window starts on the registered calendar's first day.
    public static IReadOnlyList<KpiPeriodValue> MonthToDateValues(KpiDefinition definition,
        IReadOnlyDictionary<DateOnly, int> calendar, IReadOnlyList<KpiPoint> points)
    {
        if (!SupportsMonthToDate(definition))
        {
            return [];
        }
        var available = points.Where(point => point.Dimension is null && point.Status == "available" &&
            point.Value.HasValue).ToDictionary(point => point.Date);
        return available.Values.OrderBy(point => point.Date)
            .Where(point => calendar.TryGetValue(point.Date, out var day) && day is >= 2 and <= 31 &&
                point.Date.DayNumber >= day - 1 &&
                Enumerable.Range(0, day).All(offset =>
                    calendar.TryGetValue(point.Date.AddDays(offset + 1 - day), out var actual) &&
                    actual == offset + 1 && available.ContainsKey(point.Date.AddDays(offset + 1 - day))))
            .Select(point => new KpiPeriodValue(point.Date.AddDays(1 - calendar[point.Date]),
                point.Date, null, point.Value!.Value)).ToArray();
    }

    public static string? Resolve(KpiDefinition definition)
    {
        if (definition.Window != KpiWindow.Day || !BaselineKpiSql.IsKnown(definition) ||
            !BaselineKpiSql.Definitions.TryGetValue(definition.KpiId, out var current) ||
            definition.PostgreSql != current.PostgreSql)
        {
            return null;
        }
        var sql = definition.KpiId switch
        {
            "K_ORG_ONTIME" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) AS value FROM order_fact JOIN period_windows w ON date(delivered_at) BETWEEN w.period_from AND w.period_through WHERE delivered_at IS NOT NULL GROUP BY 1,2,3",
            "K_ORG_CSAT" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((AVG(score))::numeric, 2) AS value FROM csat JOIN period_windows w ON date(answered_at) BETWEEN w.period_from AND w.period_through GROUP BY 1,2,3",
            "K_ORG_FRT_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (first_response_at - created_at)) / 86400.0))*24))::numeric, 2) AS value FROM ticket_fact JOIN period_windows w ON date(first_response_at) BETWEEN w.period_from AND w.period_through WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1,2,3",
            "K_WF1_SLA" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((((EXTRACT(JULIAN FROM paid_at) - 0.5)::double precision - (EXTRACT(JULIAN FROM created_at) - 0.5)::double precision)*24.0<=1 AND ((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24<=12 AND ((EXTRACT(EPOCH FROM (handed_over_at - picked_at)) / 86400.0))*24<=6 AND delivered_at<=promised_by)::integer))::numeric, 1) AS value FROM order_fact JOIN period_windows w ON date(delivered_at) BETWEEN w.period_from AND w.period_through WHERE delivered_at IS NOT NULL GROUP BY 1,2,3",
            "K_WF2_SLA" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (resolved_at - created_at)) / 86400.0))*24<=48)::integer))::numeric, 1) AS value FROM ticket_fact JOIN period_windows w ON date(resolved_at) BETWEEN w.period_from AND w.period_through WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1,2,3",
            "K_SAL_PAYFAIL" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((failed_at IS NOT NULL)::integer))::numeric, 2) AS value FROM order_fact JOIN period_windows w ON date(created_at) BETWEEN w.period_from AND w.period_through GROUP BY 1,2,3",
            "K_SAL_PAYFAIL_BY_CH" => "SELECT w.period_from,w.period_through,channel AS dim,ROUND((100.0*AVG((failed_at IS NOT NULL)::integer))::numeric, 2) AS value FROM order_fact JOIN period_windows w ON date(created_at) BETWEEN w.period_from AND w.period_through GROUP BY 1,2,3",
            "K_ENT_FC_SLA" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (first_contact_at - created_at)) / 86400.0))*24<=24)::integer))::numeric, 1) AS value FROM lead_fact JOIN period_windows w ON date(first_contact_at) BETWEEN w.period_from AND w.period_through WHERE first_contact_at IS NOT NULL GROUP BY 1,2,3",
            "K_DIG_SPEND" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((SUM(spend_toman)/1e6)::numeric, 1) AS value FROM mkt_daily JOIN period_windows w ON date BETWEEN w.period_from AND w.period_through GROUP BY 1,2,3",
            "K_OPS_ONTIME" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) AS value FROM order_fact JOIN period_windows w ON date(delivered_at) BETWEEN w.period_from AND w.period_through WHERE delivered_at IS NOT NULL GROUP BY 1,2,3",
            "K_OPS_PICK_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24))::numeric, 2) AS value FROM order_fact JOIN period_windows w ON date(picked_at) BETWEEN w.period_from AND w.period_through WHERE picked_at IS NOT NULL GROUP BY 1,2,3",
            "K_WH_PICK_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24))::numeric, 2) AS value FROM order_fact JOIN period_windows w ON date(picked_at) BETWEEN w.period_from AND w.period_through WHERE picked_at IS NOT NULL GROUP BY 1,2,3",
            "K_WH_PICK_12H_PCT" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (picked_at - paid_at)) / 86400.0))*24<=12)::integer))::numeric, 1) AS value FROM order_fact JOIN period_windows w ON date(picked_at) BETWEEN w.period_from AND w.period_through WHERE picked_at IS NOT NULL GROUP BY 1,2,3",
            "K_WH_INSPECT_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (inspected_at - first_response_at)) / 86400.0))*24))::numeric, 2) AS value FROM ticket_fact JOIN period_windows w ON date(inspected_at) BETWEEN w.period_from AND w.period_through WHERE inspected_at IS NOT NULL GROUP BY 1,2,3",
            "K_SHP_HANDOVER_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (handed_over_at - picked_at)) / 86400.0))*24))::numeric, 2) AS value FROM order_fact JOIN period_windows w ON date(handed_over_at) BETWEEN w.period_from AND w.period_through WHERE handed_over_at IS NOT NULL GROUP BY 1,2,3",
            "K_SHP_ONTIME" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) AS value FROM order_fact JOIN period_windows w ON date(delivered_at) BETWEEN w.period_from AND w.period_through WHERE delivered_at IS NOT NULL GROUP BY 1,2,3",
            "K_SHP_ONTIME_BY_CITY" => "SELECT w.period_from,w.period_through,city AS dim,ROUND((100.0*AVG((delivered_at<=promised_by)::integer))::numeric, 1) AS value FROM order_fact JOIN period_windows w ON date(delivered_at) BETWEEN w.period_from AND w.period_through WHERE delivered_at IS NOT NULL GROUP BY 1,2,3",
            "K_SHP_DELIV_DAYS_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (delivered_at - paid_at)) / 86400.0))*24)/24)::numeric, 2) AS value FROM order_fact JOIN period_windows w ON date(delivered_at) BETWEEN w.period_from AND w.period_through WHERE delivered_at IS NOT NULL GROUP BY 1,2,3",
            "K_SUP_FRT_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (first_response_at - created_at)) / 86400.0))*24))::numeric, 2) AS value FROM ticket_fact JOIN period_windows w ON date(first_response_at) BETWEEN w.period_from AND w.period_through WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1,2,3",
            "K_SUP_CSAT" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((AVG(score))::numeric, 2) AS value FROM csat JOIN period_windows w ON date(answered_at) BETWEEN w.period_from AND w.period_through GROUP BY 1,2,3",
            "K_RSP_FRT_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (first_response_at - created_at)) / 86400.0))*24))::numeric, 2) AS value FROM ticket_fact JOIN period_windows w ON date(first_response_at) BETWEEN w.period_from AND w.period_through WHERE first_response_at IS NOT NULL AND team_id='T_RSP' GROUP BY 1,2,3",
            "K_RSP_CSAT" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((AVG(score))::numeric, 2) AS value FROM csat JOIN tickets t USING(ticket_id) JOIN period_windows w ON date(answered_at) BETWEEN w.period_from AND w.period_through WHERE t.team_id='T_RSP' GROUP BY 1,2,3",
            "K_CMP_RES_48H_PCT" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((100.0*AVG((((EXTRACT(EPOCH FROM (resolved_at - created_at)) / 86400.0))*24<=48)::integer))::numeric, 1) AS value FROM ticket_fact JOIN period_windows w ON date(resolved_at) BETWEEN w.period_from AND w.period_through WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1,2,3",
            "K_CMP_RES_MED" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND((percentile_cont(0.5) WITHIN GROUP (ORDER BY ((EXTRACT(EPOCH FROM (resolved_at - created_at)) / 86400.0))*24))::numeric, 2) AS value FROM ticket_fact JOIN period_windows w ON date(resolved_at) BETWEEN w.period_from AND w.period_through WHERE team_id='T_CMP' AND resolved_at IS NOT NULL GROUP BY 1,2,3",
            "K_RSP_FRT_2H_PCT" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND(100.0 * AVG(( ((EXTRACT(JULIAN FROM first_response_at) - 0.5)::double precision - (EXTRACT(JULIAN FROM created_at) - 0.5)::double precision) * 24.0 <= 2 )::integer), 1) AS value FROM ticket_fact JOIN period_windows w ON date(first_response_at) BETWEEN w.period_from AND w.period_through WHERE team_id='T_RSP' AND first_response_at IS NOT NULL GROUP BY 1,2,3",
            "K_SAL_CONV" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND(100.0*SUM(o.n)/NULLIF(SUM(s.n),0),2) AS value FROM (SELECT date d,SUM(sessions) n FROM web_sessions GROUP BY 1) s JOIN (SELECT date(created_at) d,COUNT(*) n FROM orders GROUP BY 1) o USING(d) JOIN period_windows w ON s.d BETWEEN w.period_from AND w.period_through GROUP BY 1,2,3",
            "K_WH_DAMAGE_RATE" => "SELECT w.period_from,w.period_through,NULL::text AS dim,ROUND(100.0*SUM(COALESCE(t.n,0))/NULLIF(SUM(o.n),0),2) AS value FROM cal c JOIN (SELECT date(delivered_at) d,COUNT(*) n FROM order_fact WHERE delivered_at IS NOT NULL GROUP BY 1) o ON o.d=c.d LEFT JOIN (SELECT date(created_at) d,COUNT(*) n FROM tickets WHERE category='کالای معیوب' GROUP BY 1) t ON t.d=c.d JOIN period_windows w ON c.d BETWEEN w.period_from AND w.period_through GROUP BY 1,2,3",
            _ => null
        };
        return sql is null ? null : """
            WITH period_windows AS (
                SELECT a.d AS period_from,b.d AS period_through
                FROM cal a JOIN cal b ON b.d BETWEEN a.d AND a.d+29
            )
            """ + "\n" + sql;
    }
}

public sealed record KpiPeriodValue(DateOnly From, DateOnly Through, string? Dimension, decimal Value);
