using System.Globalization;
using System.Text.RegularExpressions;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed partial class AdHocEvidenceQuery
{
    private AdHocEvidenceQuery(string relation, string[] columns, object? filter, string? filterColumn)
    {
        Relation = relation;
        Columns = Array.AsReadOnly(columns);
        Filter = filter;
        FilterColumn = filterColumn;
    }

    internal string Relation { get; }
    internal IReadOnlyList<string> Columns { get; }
    internal object? Filter { get; }
    internal string? FilterColumn { get; }

    internal static AdHocEvidenceQuery? Parse(string sql, EvidenceResource resource)
    {
        if (sql.Length is 0 or > 2048)
        {
            return null;
        }

        var match = SelectStatement().Match(sql);
        if (!match.Success)
        {
            return null;
        }

        var requestedRelation = match.Groups["relation"].Value.ToLowerInvariant();
        var (relation, allowedColumns) = resource switch
        {
            EvidenceResource.Metrics when requestedRelation == "metric_history" =>
                ("metric_history", "scope_id period measure dimension_type dimension_value value source_query_id"),
            EvidenceResource.Metrics => ("metrics", "scope_id period measure value source_query_id"),
            EvidenceResource.SalesTarget => ("sales_target", "scope_id period measure value source_query_id"),
            EvidenceResource.WorkloadTotals => ("workload_totals", "scope_id period measure value"),
            EvidenceResource.Workflow => ("workflows", "workflow_id stage period within_sla sla_population median_hours backlog bottleneck"),
            EvidenceResource.Workload => ("workload", "member_id open_tasks"),
            _ => ("", "")
        };
        if (relation.Length == 0 || requestedRelation != relation)
        {
            return null;
        }

        var columns = match.Groups["columns"].Value.Split(',', StringSplitOptions.TrimEntries)
            .Select(column => column.ToLowerInvariant()).ToArray();
        var allowed = allowedColumns.Split(' ');
        if (columns.Length != columns.Distinct(StringComparer.Ordinal).Count() || columns.Any(column => !allowed.Contains(column)))
        {
            return null;
        }

        var filterColumn = match.Groups["filter"].Value.ToLowerInvariant();
        var literal = match.Groups["literal"].Value;
        if (filterColumn.Length == 0)
        {
            return new(relation, columns, null, null);
        }

        if (!allowed.Contains(filterColumn) || filterColumn is "scope_id" or "member_id")
        {
            return null;
        }

        object? filter = filterColumn switch
        {
            "period" when DateOnly.TryParseExact(literal.Trim('\''), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var period) => period,
            "measure" or "workflow_id" or "source_query_id" or "dimension_type" or "dimension_value"
                when literal.StartsWith('\'') => literal[1..^1],
            "stage" or "open_tasks" or "within_sla" or "sla_population" or "backlog"
                when int.TryParse(literal, CultureInfo.InvariantCulture, out var number) => number,
            "value" or "median_hours" when decimal.TryParse(literal, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) => number,
            "bottleneck" when bool.TryParse(literal, out var flag) => flag,
            _ => null
        };
        return filter is null ? null : new(relation, columns, filter, filterColumn);
    }

    // The grammar accepts a single projection over one approved view. The adapter rebuilds the command from it.
    [GeneratedRegex("""
        \A\s*select\s+(?<columns>[a-z_]+(?:\s*,\s*[a-z_]+)*)\s+from\s+(?:scoped_evidence\.)?(?<relation>[a-z_]+)(?:\s+where\s+(?<filter>[a-z_]+)\s*=\s*(?<literal>'[\p{L}\p{M}0-9_.: -]{1,100}'|-?[0-9]+(?:\.[0-9]+)?|true|false))?\s*;?\s*\z
        """, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SelectStatement();
}
