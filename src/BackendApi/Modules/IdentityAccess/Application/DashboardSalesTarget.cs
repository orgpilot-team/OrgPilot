using System.Globalization;
using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Q03 is a separate analytical result, not a registered KPI or a client-side calculation.
// Preserve the authoritative scoped evidence receipt, cutoff and exact decimal values.
internal sealed record DashboardSalesTarget(EvidenceSnapshot Snapshot, string ScopeId, DateOnly Cutoff,
    Guid QueryId, string Outcome, string? NetRevenueMillionToman, string? ProportionalTargetAttainmentPct,
    IReadOnlyList<string> SourceQueryIds)
{
    internal static DashboardSalesTarget? FromRead(EvidenceSnapshot snapshot, string scopeId,
        DateOnly cutoff, EvidenceRead read)
    {
        if (read.Outcome == "refused_out_of_scope")
        {
            return null;
        }

        DashboardSalesTarget Unavailable() =>
            new(snapshot, scopeId, cutoff, read.QueryId, "data_unavailable", null, null, []);

        if (read.Outcome != "available" || read.QueryId == Guid.Empty || read.Rows.Count != 2)
        {
            return Unavailable();
        }

        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in read.Rows)
        {
            if (row.ValueKind != JsonValueKind.Object ||
                Text(row, "scope_id") != scopeId ||
                Text(row, "period") != cutoff.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ||
                Text(row, "measure") is not ("net_revenue_million_toman" or "proportional_target_attainment_pct") ||
                Text(row, "source_query_id") is not { Length: > 0 } source ||
                !row.TryGetProperty("value", out var number) || number.ValueKind != JsonValueKind.Number ||
                !number.TryGetDecimal(out var value) || !values.TryAdd(Text(row, "measure")!, value))
            {
                return Unavailable();
            }
            sources.Add(source);
        }

        if (!values.TryGetValue("net_revenue_million_toman", out var revenue) ||
            !values.TryGetValue("proportional_target_attainment_pct", out var attainment))
        {
            return Unavailable();
        }

        return new(snapshot, scopeId, cutoff, read.QueryId, "available",
            revenue.ToString(CultureInfo.InvariantCulture), attainment.ToString(CultureInfo.InvariantCulture),
            sources.Order(StringComparer.Ordinal).ToArray());
    }

    private static string? Text(JsonElement row, string field) =>
        row.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
