using System.Text.RegularExpressions;

namespace OrgPilot.Foundation.Configuration;

// Closed aggregate grammar. Matching a canonical statement selects a fixed AST;
// no caller-controlled function, identifier, predicate or expression is executed.
public sealed record NativeKpiPlan(string Sql, string Source, string PreviewCte, decimal Expected);

public static class NativeKpiSql
{
    public const string Policy = "product-native-v1";
    public static bool ValidId(string? value) => value is { Length: >= 1 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    public static NativeKpiPlan Parse(string sql, string entityId)
    {
        if (!ValidId(entityId) || string.IsNullOrWhiteSpace(sql) || sql.Length > 512)
            throw new InvalidDataException("Invalid native KPI SQL or scope.");
        var candidates = entityId == "ORG" ? new NativeKpiPlan[]
        {
            new("SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date", "web_sessions",
                "web_sessions AS (SELECT DATE '2026-01-01' AS date, 2::numeric AS sessions)", 2),
            new("SELECT date AS d, SUM(clicks) AS value FROM mkt_daily GROUP BY date", "mkt_daily",
                "mkt_daily AS (SELECT DATE '2026-01-01' AS date, 2::numeric AS clicks)", 2),
            new("SELECT date AS d, SUM(impressions) AS value FROM mkt_daily GROUP BY date", "mkt_daily",
                "mkt_daily AS (SELECT DATE '2026-01-01' AS date, 2::numeric AS impressions)", 2),
            new("SELECT date AS d, SUM(leads) AS value FROM mkt_daily GROUP BY date", "mkt_daily",
                "mkt_daily AS (SELECT DATE '2026-01-01' AS date, 2::numeric AS leads)", 2),
            new("SELECT date AS d, SUM(spend_toman) AS value FROM mkt_daily GROUP BY date", "mkt_daily",
                "mkt_daily AS (SELECT DATE '2026-01-01' AS date, 2::numeric AS spend_toman)", 2),
            new("SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM orders GROUP BY CAST(created_at AS date)",
                "orders", "orders AS (SELECT TIMESTAMP '2026-01-01 12:00:00' AS created_at)", 1)
        } : new NativeKpiPlan[]
        {
            new($"SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets WHERE team_id = '{entityId}' GROUP BY CAST(created_at AS date)",
                "tickets", $"tickets AS (SELECT TIMESTAMP '2026-01-01 12:00:00' AS created_at, '{entityId}'::text AS team_id UNION ALL SELECT TIMESTAMP '2026-01-01 12:00:00', 'other-scope!')", 1),
            new($"SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks WHERE team_id = '{entityId}' GROUP BY CAST(created_at AS date)",
                "tasks", $"tasks AS (SELECT TIMESTAMP '2026-01-01 12:00:00' AS created_at, '{entityId}'::text AS team_id UNION ALL SELECT TIMESTAMP '2026-01-01 12:00:00', 'other-scope!')", 1)
        };
        var canonical = Regex.Replace(sql.Trim(), @"\s+", " ");
        return candidates.SingleOrDefault(plan => plan.Sql == canonical)
            ?? throw new InvalidDataException("SQL is outside the supported native aggregate grammar.");
    }
}
