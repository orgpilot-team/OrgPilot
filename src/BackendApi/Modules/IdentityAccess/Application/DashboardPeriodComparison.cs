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
        RegisteredMetricRead current, RegisteredMetricRead previous)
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

        if (current.Rows.Count == 0 || previous.Rows.Count == 0)
            return Result("data_unavailable");
        if (current.Truncated || previous.Truncated || current.Rows.Count != expected || previous.Rows.Count != expected ||
            !Covers(currentSelection, current, expected) || !Covers(previousSelection, previous, expected))
            return Result("incomplete");

        var all = current.Rows.Concat(previous.Rows).ToArray();
        var first = all[0];
        if (all.Any(row => row.Metric.DefinitionId != first.Metric.DefinitionId ||
            row.Metric.Unit != first.Metric.Unit || row.Metric.Precision != first.Metric.Precision ||
            !row.Dependencies.Order(StringComparer.Ordinal).SequenceEqual(first.Dependencies.Order(StringComparer.Ordinal))))
            return Result("non_comparable");

        // This increment supports only the difference between two registered daily observations.
        // It does not present rolling/MTD observations as an aggregate over a selected period.
        if (expected != 1)
            return Result("non_comparable");

        try
        {
            return Result("available", "observed_value", current.Rows[0].Metric.Value,
                previous.Rows[0].Metric.Value, first.Metric.DefinitionId, first.Metric.Unit);
        }
        catch (OverflowException)
        {
            return Result("non_comparable");
        }
    }

    private static bool Covers(RegisteredMetricSelection selection, RegisteredMetricRead read, int expected) =>
        read.Rows.Select(row => row.Metric.Period).Distinct().Count() == expected &&
        read.Rows.All(row => row.Metric.Period >= selection.PeriodStart && row.Metric.Period <= selection.PeriodEnd &&
            row.Metric.ScopeId == selection.ScopeId && row.Metric.KpiId == selection.Measures[0] &&
            row.Metric.DimensionType == selection.DimensionType && row.Metric.DimensionValue == selection.DimensionValue &&
            !string.IsNullOrWhiteSpace(row.Metric.DefinitionId) && !string.IsNullOrWhiteSpace(row.Metric.Unit) &&
            !string.IsNullOrWhiteSpace(row.Metric.QueryId));
}
