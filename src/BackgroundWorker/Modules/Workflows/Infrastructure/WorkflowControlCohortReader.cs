using Npgsql;
using System.Text.Json;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;

namespace OrgPilot.BackgroundWorker.Persistence;

/// <summary>Reads aggregate membership using the registered PostgreSQL cohort semantics; never returns individual records.</summary>
internal static class WorkflowControlCohortReader
{
    private sealed record Ratio(string Relation, string Predicate, string Expression, string? Dimension = null);
    private const string PaymentPredicate = "date(created_at)=@day";
    private const string DeliveryPredicate = "date(delivered_at)=@day";
    private const string ComplaintPredicate = "team_id='T_CMP' AND date(resolved_at)=@day";
    private const string ComplaintSla = "((EXTRACT(EPOCH FROM (resolved_at-created_at))/86400.0)*24<=48)";
    private static readonly Dictionary<string, Ratio> Ratios = new(StringComparer.Ordinal)
    {
        ["K_WF1_SLA"] = new("order_fact", DeliveryPredicate,
            "((EXTRACT(JULIAN FROM paid_at)-0.5)::double precision-(EXTRACT(JULIAN FROM created_at)-0.5)::double precision)*24.0<=1 AND ((EXTRACT(EPOCH FROM (picked_at-paid_at))/86400.0)*24)<=12 AND ((EXTRACT(EPOCH FROM (handed_over_at-picked_at))/86400.0)*24)<=6 AND delivered_at<=promised_by"),
        ["K_WF2_SLA"] = new("ticket_fact", ComplaintPredicate, ComplaintSla),
        ["K_WF3_SLA_7D"] = new("lead_fact", "date(COALESCE(won_at,lost_at)) BETWEEN @day-6 AND @day",
            "((EXTRACT(EPOCH FROM (first_contact_at-created_at))/86400.0)*24)<=24 AND ((EXTRACT(EPOCH FROM (proposal_at-qualified_at))/86400.0)*24)<=120 AND ((EXTRACT(EPOCH FROM (COALESCE(won_at,lost_at)-proposal_at))/86400.0)*24)<=720"),
        ["K_SAL_PAYFAIL"] = new("order_fact", PaymentPredicate, "failed_at IS NOT NULL"),
        ["K_SAL_PAYFAIL_BY_CH"] = new("order_fact", PaymentPredicate, "failed_at IS NOT NULL", "channel"),
        ["K_WH_PICK_12H_PCT"] = new("order_fact", "date(picked_at)=@day",
            "((EXTRACT(EPOCH FROM (picked_at-paid_at))/86400.0)*24<=12)"),
        ["K_SHP_ONTIME"] = new("order_fact", DeliveryPredicate, "delivered_at<=promised_by"),
        ["K_SHP_ONTIME_BY_CITY"] = new("order_fact", DeliveryPredicate, "delivered_at<=promised_by", "city"),
        ["K_CMP_RES_48H_PCT"] = new("ticket_fact", ComplaintPredicate, ComplaintSla),
        ["K_ENT_FC_SLA"] = new("lead_fact", "date(first_contact_at)=@day",
            "((EXTRACT(EPOCH FROM (first_contact_at-created_at))/86400.0)*24<=24)"),
        ["K_ENT_WINRATE_30D"] = new("lead_fact", "date(COALESCE(won_at,lost_at)) BETWEEN @day-29 AND @day", "won_at IS NOT NULL")
    };

    private static readonly Dictionary<string, (string Table, string Start, string End, string Extra)> Medians = new(StringComparer.Ordinal)
    {
        ["K_WH_PICK_MED"] = ("order_fact", "paid_at", "picked_at", ""),
        ["K_OPS_PICK_MED"] = ("order_fact", "paid_at", "picked_at", ""),
        ["K_SHP_HANDOVER_MED"] = ("order_fact", "picked_at", "handed_over_at", ""),
        ["K_SHP_DELIV_DAYS_MED"] = ("order_fact", "paid_at", "delivered_at", ""),
        ["K_RSP_FRT_MED"] = ("ticket_fact", "created_at", "first_response_at", " AND team_id='T_RSP'"),
        ["K_WH_INSPECT_MED"] = ("ticket_fact", "first_response_at", "inspected_at", ""),
        ["K_CMP_RES_MED"] = ("ticket_fact", "created_at", "resolved_at", " AND team_id='T_CMP'")
    };
    private const string PaymentOutcome = """
        CASE WHEN paid_at > failed_at THEN 'failed-then-paid'
             WHEN cancelled_at IS NOT NULL AND paid_at IS NULL THEN 'cancelled-unpaid'
             WHEN paid_at IS NULL THEN 'continuation-unverified'
             ELSE 'other-observed-payment' END
        """;
    private static readonly string[] PaymentGroups =
        ["failed-then-paid", "cancelled-unpaid", "continuation-unverified", "other-observed-payment"];

    internal static async Task<IReadOnlyDictionary<(string Kpi, string? Dimension), WorkflowControlCohort>> ReadAsync(
        string connectionString, ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, CancellationToken token)
    {
        // Only the pinned baseline translations can use these cohort expressions.
        bool Supported(string id) => definitions.TryGetValue(id, out var definition) &&
            BaselineKpiSql.IsKnown(definition) && BaselineKpiSql.Definitions.TryGetValue(id, out var baseline) &&
            baseline.PostgreSql == definition.PostgreSql;
        var result = new Dictionary<(string, string?), WorkflowControlCohort>();
        var selects = new List<string>();
        foreach (var (id, ratio) in Ratios.Where(pair => Supported(pair.Key)))
        {
            var dimension = ratio.Dimension ?? "NULL::text";
            var payment = id.StartsWith("K_SAL_PAYFAIL", StringComparison.Ordinal);
            var extras = payment ? "jsonb_build_object(" + string.Join(",",
                PaymentGroups.Select(group => $"'{group}',COUNT(*) FILTER (WHERE ok AND outcome='{group}')")) + ")" : "'{}'::jsonb";
            selects.Add($"SELECT '{id}'::text, {dimension}, COUNT(*)::integer, COUNT(ok)::integer, " +
                $"COUNT(*) FILTER (WHERE ok)::integer, {extras} FROM (SELECT {ratio.Expression} AS ok" +
                (ratio.Dimension is null ? "" : $", {ratio.Dimension}") +
                (payment ? $", {PaymentOutcome} AS outcome" : "") +
                $" FROM {ratio.Relation} WHERE {ratio.Predicate}) AS cohort" +
                (ratio.Dimension is null ? "" : $" GROUP BY {ratio.Dimension}"));
        }
        foreach (var (id, median) in Medians.Where(pair => Supported(pair.Key)))
        {
            selects.Add($"SELECT '{id}'::text,NULL::text,COUNT(*)::integer,COUNT({median.Start})::integer,0," +
                $"jsonb_build_object('contributing',COUNT({median.Start}),'excluded',COUNT(*)-COUNT({median.Start})) " +
                $"FROM {median.Table} WHERE date({median.End})=@day{median.Extra}");
        }
        if (Supported("K_SAL_CONV"))
            selects.Add("""
                SELECT 'K_SAL_CONV'::text,NULL::text,0,0,0,
                    jsonb_build_object('orders',(SELECT COUNT(*) FROM orders WHERE date(created_at)=@day),
                        'sessions',(SELECT SUM(sessions) FROM web_sessions WHERE date=@day))
                """);
        if (Supported("K_DIG_CPL_7D"))
            selects.Add("""
                SELECT 'K_DIG_CPL_7D'::text,NULL::text,0,0,0,
                    jsonb_build_object('spend-toman',SUM(spend_toman),'marketing-leads',SUM(leads))
                FROM mkt_daily WHERE date BETWEEN @day-6 AND @day
                """);
        if (selects.Count == 0) return result;
        var sql = string.Join("\nUNION ALL\n", selects);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using (var settings = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY; SET LOCAL TIME ZONE 'Asia/Tehran'; SET LOCAL statement_timeout = '60s'",
            connection, transaction))
        {
            await settings.ExecuteNonQueryAsync(token);
        }
        await using var command = new NpgsqlCommand(PostgreSqlProjection.Bind(sql), connection, transaction);
        command.Parameters.AddWithValue("day", projection.Snapshot.Cutoff);
        command.Parameters.AddWithValue("data", projection.InputFor(["orders", "order_events", "tickets",
            "ticket_events", "crm_leads", "crm_lead_events", "web_sessions", "mkt_daily"]));
        await using var reader = await command.ExecuteReaderAsync(token);
        var byKpi = runs.ToDictionary(run => run.KpiId, StringComparer.Ordinal);
        while (await reader.ReadAsync(token))
        {
            var id = reader.GetString(0);
            var dim = reader.IsDBNull(1) ? null : reader.GetString(1);
            var population = reader.GetInt32(2);
            var eligible = reader.GetInt32(3);
            var numerator = reader.GetInt32(4);
            var run = byKpi.GetValueOrDefault(id);
            if (run is null || run.SnapshotId != projection.Snapshot.Id || run.DefinitionId != definitions[id].Id)
                continue;
            var point = run.Points.SingleOrDefault(p => p.Date == projection.Snapshot.Cutoff && p.Dimension == dim);
            using var json = JsonDocument.Parse(reader.GetString(5));
            var details = json.RootElement.EnumerateObject().ToDictionary(p => p.Name,
                p => p.Value.ValueKind == JsonValueKind.Null ? (decimal?)null : p.Value.GetDecimal(), StringComparer.Ordinal);
            string? group = null;
            if (Ratios.ContainsKey(id))
            {
                group = id.StartsWith("K_SAL_PAYFAIL", StringComparison.Ordinal) ? "failed-attempt" :
                    id == "K_ENT_WINRATE_30D" ? "won" : "within-sla";
                if (point is { Status: "available", Value: { } value } &&
                    (eligible <= 0 || decimal.Round(100m * numerator / eligible, run.Precision ?? 1,
                        MidpointRounding.AwayFromZero) != value))
                    continue;
            }
            else if (point is { Status: "available", Value: { } measured } && id is "K_SAL_CONV" or "K_DIG_CPL_7D")
            {
                var (n, d, factor) = id == "K_SAL_CONV"
                    ? (details["orders"], details["sessions"], 100m)
                    : (details["spend-toman"], details["marketing-leads"], 0.001m);
                if (n is null || d is null or 0 || decimal.Round(n.Value * factor / d.Value,
                    run.Precision ?? (id == "K_SAL_CONV" ? 2 : 0), MidpointRounding.AwayFromZero) != measured)
                    continue;
            }
            // Missing/invalid populations are represented by null groups in the projection,
            // never by these unverified raw counts. Available ratios must reconcile exactly.
            result.Add((id, dim), new(group, numerator, eligible, population - eligible, details));
        }
        // A registered dimension can have no current members while still existing in history.
        // Never synthesize a group if a measured value failed the reconciliation above.
        foreach (var (id, ratio) in Ratios.Where(pair => Supported(pair.Key) && pair.Value.Dimension is not null))
        {
            if (!byKpi.TryGetValue(id, out var run)) continue;
            foreach (var dim in run.Points.Select(p => p.Dimension).OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (result.ContainsKey((id, dim)) || run.Points.Any(p =>
                        p.Date == projection.Snapshot.Cutoff && p.Dimension == dim && p.Status == "available" && p.Value is not null))
                    continue;
                var payment = id.StartsWith("K_SAL_PAYFAIL", StringComparison.Ordinal);
                result.Add((id, dim), new(payment ? "failed-attempt" : "within-sla", 0, 0, 0,
                    payment ? PaymentGroups.ToDictionary(group => group, _ => (decimal?)0, StringComparer.Ordinal) : null));
            }
        }
        return result;
    }
}
