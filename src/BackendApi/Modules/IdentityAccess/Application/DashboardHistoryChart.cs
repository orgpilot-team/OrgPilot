using System.Collections.Immutable;
using System.Globalization;
using OrgPilot.ChartPresentation.Building;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal static class DashboardHistoryChart
{
    private const string Measure = "K_ORG_NET_REV";
    private const int Days = 7;

    internal static ChartBuildResult Build(DashboardAccessContext access, DateOnly cutoff,
        RegisteredMetricSelection selection, RegisteredMetricRead read, ChartPolicy policy)
    {
        if (access is not { Role: ManagementRole.SeniorManager, ManagedScopeType: ManagedScopeType.Organization } ||
            selection.ScopeId != access.ScopeId || selection.Measures is not [Measure] ||
            selection.PeriodEnd != cutoff || cutoff.DayNumber - selection.PeriodStart.DayNumber != Days - 1 ||
            selection is not { Limit: Days, BeforePeriod: null, AfterDimensionValue: null,
                DimensionType: null, DimensionValue: null })
        {
            return Unavailable("incompatible_shape");
        }
        if (read.Outcome != "available" || read.Truncated || read.Rows.Count < Days)
        {
            // A missing day has no verified point or source query to cite.
            return Unavailable("data_unavailable");
        }

        var metrics = read.Rows.Select(row => row.Metric).OrderBy(metric => metric.Period).ToArray();
        if (metrics.Any(metric => metric.ScopeId != access.ScopeId || metric.KpiId != Measure ||
                metric.Period < selection.PeriodStart || metric.Period > cutoff ||
                string.IsNullOrWhiteSpace(metric.Id) || string.IsNullOrWhiteSpace(metric.QueryId) ||
                string.IsNullOrWhiteSpace(metric.DefinitionId)) ||
            metrics.Select(metric => metric.Period).Distinct().Count() != metrics.Length ||
            metrics.Select(metric => metric.Id).Distinct(StringComparer.Ordinal).Count() != metrics.Length)
        {
            return Unavailable("invalid_lineage");
        }

        var definition = metrics[0];
        if (metrics.Any(metric => metric.DimensionType is not null || metric.DimensionValue is not null ||
                metric.DefinitionId != definition.DefinitionId || metric.Unit != definition.Unit ||
                metric.Precision != definition.Precision || metric.Label != definition.Label))
        {
            return Unavailable("incompatible_shape");
        }

        const string id = "history/" + Measure;
        var version = AuditService.HashOf(new { access.Snapshot, selection.PeriodStart, selection.PeriodEnd,
            policy.EffectiveVersion, Points = metrics });
        var source = new ChartSource("dashboard", id, version, access.ScopeId, access.Snapshot.Id);
        var dates = metrics.Select(metric => metric.Period.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray();
        var categories = dates.Select((date, index) => new ChartCategory(date, date, index)).ToImmutableArray();
        var points = metrics.Select((metric, index) => new ChartPointInput(dates[index], metric.Value,
            new ChartLineage(metric.QueryId, metric.Id, metric.ScopeId, source.SnapshotId, version, metric.KpiId)))
            .ToImmutableArray();
        var evidence = new ChartEvidence(id, source, Measure, definition.Label, new(definition.Unit, definition.Precision),
            ChartResultShape.TimeSeries, categories, [new(Measure, definition.Label, 0, definition.Unit, points)],
            From: selection.PeriodStart, Through: cutoff, Grouping: "date");
        return ChartSpecBuilder.Build(new("line", Measure, selection.PeriodStart, cutoff, "date"), evidence, policy);
    }

    private static ChartBuildResult Unavailable(string code) => new("unavailable", null, code);
}
