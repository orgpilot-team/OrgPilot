using System.Globalization;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Compare only authorized, verified observations from equal adjacent windows.
// A multi-day aggregate requires an explicitly registered calculation method;
// daily percentages, medians and cumulative values are not additive by default.
internal sealed record DashboardPeriodWindow(DateOnly From, DateOnly Through, Guid QueryId,
    int ObservedDays, int ExpectedDays, string? Value, IReadOnlyList<string> SourceQueryIds);

internal sealed record DashboardPeriodComparison(EvidenceSnapshot Snapshot, string ScopeId, string Measure,
    DateOnly Cutoff, string Outcome, string? Method, DashboardPeriodWindow Current,
    DashboardPeriodWindow Previous, string? Difference, string? DefinitionId, string? Unit)
{
    internal static DashboardPeriodComparison Build(EvidenceSnapshot snapshot, DateOnly cutoff,
        RegisteredMetricSelection currentSelection, RegisteredMetricSelection previousSelection,
        RegisteredMetricRead current, RegisteredMetricRead previous, string? aggregationMethod = null,
        decimal? currentRevenue = null, decimal? previousRevenue = null)
    {
        var expected = currentSelection.PeriodEnd.DayNumber - currentSelection.PeriodStart.DayNumber + 1;
        DashboardPeriodWindow Window(RegisteredMetricSelection selection, RegisteredMetricRead read, decimal? value = null) =>
            new(selection.PeriodStart, selection.PeriodEnd, read.QueryId,
                read.Rows.Select(row => row.Metric.Period).Distinct().Count(), expected,
                value?.ToString(CultureInfo.InvariantCulture),
                read.Rows.Select(row => row.Metric.QueryId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());

        DashboardPeriodComparison Result(string outcome, string? method = null, decimal? currentValue = null,
            decimal? previousValue = null, string? definitionId = null, string? unit = null) =>
            new(snapshot, currentSelection.ScopeId, currentSelection.Measures[0], cutoff, outcome, method,
                Window(currentSelection, current, currentValue), Window(previousSelection, previous, previousValue),
                currentValue is { } c && previousValue is { } p ? (c - p).ToString(CultureInfo.InvariantCulture) : null,
                definitionId, unit);

        if (VerifyWindows(cutoff, currentSelection, previousSelection, current, previous) is { } error)
        {
            return Result(error);
        }
        var all = current.Rows.Concat(previous.Rows).ToArray();
        var first = all[0];

        // Counts are exact and additive; backlog is a point-in-time observation.
        // Never average percentages/medians or sum rolling, MTD or rounded currency points.
        try
        {
            if (expected == 1)
            {
                return Result("available", "observed_value", current.Rows[0].Metric.Value,
                    previous.Rows[0].Metric.Value, first.Metric.DefinitionId, first.Metric.Unit);
            }
            if (aggregationMethod is "sum_exact_revenue" or "registered_population" or "registered_month_to_date")
            {
                return currentRevenue.HasValue && previousRevenue.HasValue
                    ? Result("available", aggregationMethod, currentRevenue, previousRevenue,
                        first.Metric.DefinitionId, first.Metric.Unit)
                    : Result("data_unavailable");
            }
            if (aggregationMethod == "sum_daily_counts" &&
                all.All(row => row.Metric.Value >= 0 && decimal.Truncate(row.Metric.Value) == row.Metric.Value))
            {
                return Result("available", aggregationMethod, current.Rows.Sum(row => row.Metric.Value),
                    previous.Rows.Sum(row => row.Metric.Value), first.Metric.DefinitionId, first.Metric.Unit);
            }
            // The registered rolling calculation already covers precisely the selected seven days.
            // Its last point is the period result; overlapping daily rolling values are never averaged.
            if ((aggregationMethod == "registered_rolling_7d" && expected == 7) ||
                (aggregationMethod == "registered_rolling_30d" && expected == 30))
            {
                return Result("available", aggregationMethod,
                    current.Rows.Single(row => row.Metric.Period == currentSelection.PeriodEnd).Metric.Value,
                    previous.Rows.Single(row => row.Metric.Period == previousSelection.PeriodEnd).Metric.Value,
                    first.Metric.DefinitionId, first.Metric.Unit);
            }
            if (aggregationMethod == "period_end_snapshot" &&
                all.All(row => row.Metric.Value >= 0 && decimal.Truncate(row.Metric.Value) == row.Metric.Value))
            {
                return Result("available", aggregationMethod,
                    current.Rows.Single(row => row.Metric.Period == currentSelection.PeriodEnd).Metric.Value,
                    previous.Rows.Single(row => row.Metric.Period == previousSelection.PeriodEnd).Metric.Value,
                    first.Metric.DefinitionId, first.Metric.Unit);
            }
            return Result("non_comparable");
        }
        catch (OverflowException)
        {
            return Result("non_comparable");
        }
    }

    internal static RegisteredMetricSelection PreviousWindow(RegisteredMetricSelection current)
    {
        var days = current.PeriodEnd.DayNumber - current.PeriodStart.DayNumber + 1;
        return current with
        {
            PeriodStart = current.PeriodStart.AddDays(-days),
            PeriodEnd = current.PeriodStart.AddDays(-1)
        };
    }

    internal static string? VerifyWindows(DateOnly cutoff, RegisteredMetricSelection currentSelection,
        RegisteredMetricSelection previousSelection, RegisteredMetricRead current, RegisteredMetricRead previous)
    {
        var expected = currentSelection.PeriodEnd.DayNumber - currentSelection.PeriodStart.DayNumber + 1;
        if (expected <= 0 || previousSelection.PeriodEnd.DayNumber - previousSelection.PeriodStart.DayNumber + 1 != expected ||
            previousSelection.PeriodEnd.DayNumber != currentSelection.PeriodStart.DayNumber - 1 ||
            currentSelection.PeriodEnd > cutoff || currentSelection.ScopeId != previousSelection.ScopeId ||
            !currentSelection.Measures.SequenceEqual(previousSelection.Measures) ||
            currentSelection.DimensionType != previousSelection.DimensionType ||
            currentSelection.DimensionValue != previousSelection.DimensionValue)
        {
            return "non_comparable";
        }
        if (current.Outcome != "available" || previous.Outcome != "available" ||
            current.Rows.Count == 0 || previous.Rows.Count == 0)
        {
            return "data_unavailable";
        }
        if (current.Truncated || previous.Truncated || current.Rows.Count != expected || previous.Rows.Count != expected ||
            !Covers(currentSelection, current, expected) || !Covers(previousSelection, previous, expected))
        {
            return "incomplete";
        }
        var first = current.Rows[0];
        return current.Rows.Concat(previous.Rows).Any(row => row.Metric.DefinitionId != first.Metric.DefinitionId ||
            row.Metric.Unit != first.Metric.Unit || row.Metric.Precision != first.Metric.Precision ||
            !row.Dependencies.Order(StringComparer.Ordinal).SequenceEqual(first.Dependencies.Order(StringComparer.Ordinal)))
            ? "non_comparable" : null;
    }

    private static bool Covers(RegisteredMetricSelection selection, RegisteredMetricRead read, int expected) =>
        read.Rows.Select(row => row.Metric.Period).Distinct().Count() == expected &&
        read.Rows.All(row => row.Metric.Period >= selection.PeriodStart && row.Metric.Period <= selection.PeriodEnd &&
            row.Metric.ScopeId == selection.ScopeId && row.Metric.KpiId == selection.Measures[0] &&
            row.Metric.DimensionType == selection.DimensionType && row.Metric.DimensionValue == selection.DimensionValue &&
            !string.IsNullOrWhiteSpace(row.Metric.DefinitionId) && !string.IsNullOrWhiteSpace(row.Metric.Unit) &&
            !string.IsNullOrWhiteSpace(row.Metric.QueryId));
}
