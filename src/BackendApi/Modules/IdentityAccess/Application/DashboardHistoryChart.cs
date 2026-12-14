using System.Collections.Immutable;
using System.Globalization;
using OrgPilot.ChartPresentation.Building;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record DashboardChartWindow(DateOnly From, DateOnly Through, Guid QueryId);
internal sealed record DashboardChartPreviousWindow(DateOnly From, DateOnly Through, Guid QueryId,
    IReadOnlyList<DashboardMetricPoint> Points);
internal sealed record DashboardChartComparisonEvidence(DashboardChartWindow Current, DashboardChartPreviousWindow Previous);
internal sealed record DashboardChartReference(string Kind, DateOnly Date, string Value, string Unit,
    string DefinitionId, string SourceQueryId, string SnapshotId, string EvidenceRef);
internal sealed record DashboardChartPresentation(bool Comparison, string Interpolation, string Fill,
    IReadOnlyList<DashboardChartReference> References);

internal static class DashboardHistoryChart
{
    private const string Revenue = "K_ORG_NET_REV";
    private const string Orders = "K_ORG_ORDERS";
    private const string SelectionVersion = "dashboard-chart-selection-v1";

    internal static bool SupportsHistory(DashboardAccessContext access, DateOnly cutoff,
        RegisteredMetricSelection selection)
    {
        var days = Days(selection);
        if (selection.Measures.Count != 1 || selection.PeriodEnd != cutoff || days is not (7 or 14 or 30) ||
            selection.Limit < days || selection is not { BeforePeriod: null, AfterDimensionValue: null,
                DimensionType: null, DimensionValue: null })
        {
            return false;
        }
        if (selection.Measures[0] is Revenue or Orders)
        {
            return access is { Role: ManagementRole.SeniorManager, ManagedScopeType: ManagedScopeType.Organization } &&
                selection.ScopeId == access.ScopeId;
        }
        return selection.ScopeId == access.ScopeId || access.VisibleScopes.Any(scope => scope.Id == selection.ScopeId);
    }

    internal static ChartBuildResult Build(DashboardAccessContext access, DateOnly cutoff,
        RegisteredMetricSelection selection, RegisteredMetricRead read, ChartPolicy policy,
        DashboardCatalogEntry? catalog = null, string? method = null,
        RegisteredMetricSelection? previousSelection = null, RegisteredMetricRead? previous = null)
    {
        if (!SupportsHistory(access, cutoff, selection) ||
            catalog is null && selection.Measures[0] is not (Revenue or Orders) ||
            (previousSelection is null) != (previous is null))
        {
            return Unavailable("incompatible_shape");
        }
        if (previousSelection is not null && previous is not null &&
            DashboardPeriodComparison.VerifyWindows(cutoff, selection, previousSelection, read, previous) is { } error)
        {
            return Unavailable(error);
        }
        var window = catalog?.Window ?? "day";
        var type = SelectRegisteredType(selection.Measures[0], window, method, comparison: previous is not null);
        return type is null ? Unavailable("incompatible_shape") :
            BuildVerified("history/" + selection.Measures[0], access.Snapshot, selection, read, policy, type,
                catalog?.DefinitionId, catalog?.Unit, $"{window}:{method}", previous);
    }

    internal static ChartBuildResult BuildAdditional(EvidenceSnapshot snapshot, RegisteredMetricSelection selection,
        RegisteredMetricRead read, ChartPolicy policy, NativeCatalogEntry definition, string displayType, string? displayVersion) =>
        BuildVerified("additional/" + definition.KpiId, snapshot, selection, read, policy,
            displayType == "bar" ? "bar" : "line", definition.DefinitionId, definition.Unit, displayVersion);

    internal static string? SelectRegisteredType(string measure, string window, string? method,
        bool isScalar = true, bool comparison = false)
    {
        if (!isScalar)
        {
            return null;
        }
        // The catalog supplies an exact scalar definition and its registered observation window.
        // Daily flows use columns. Rates, durations, rolling and cumulative observations use lines.
        return window switch
        {
            "day" when method == "sum_daily_counts" || measure is Orders or "K_SAL_B2C_REV" or "K_DIG_SPEND" or "K_MKT_REV"
                => comparison ? "grouped_bar" : "bar",
            "day" or "rolling7" or "rolling30" or "month-to-date" or "history" => "line",
            _ => null
        };
    }

    internal static DashboardChartPresentation Present(ChartSpec chart, string? method,
        IReadOnlyList<DashboardChartReference> references)
    {
        var comparison = chart.Series.Length == 2;
        var area = chart.Type == "line" && chart.MeasureRef == Revenue && !comparison;
        var interpolation = area ? "monotone" :
            chart.Type == "line" && method == "period_end_snapshot" ? "step" : "linear";
        return new(comparison, interpolation, area ? "area" : "none", references);
    }

    internal static IReadOnlyList<DashboardChartReference> ReadReferences(EvidenceSnapshot snapshot, DateOnly cutoff,
        AuthorizedReportMetric? anchor, DashboardCatalogEntry? catalog)
    {
        if (anchor is null || anchor.Period != cutoff ||
            catalog is not { ReferenceStatus: "available", ThresholdStatus: "normal" or "warning" or "critical" } ||
            anchor.KpiId != catalog.KpiId || anchor.DefinitionId != catalog.DefinitionId ||
            anchor.Unit != catalog.Unit || anchor.QueryId != catalog.SourceQueryId)
        {
            return [];
        }
        // The cutoff assessment confirms that the rule applies on this date.
        return catalog.Rule is "threshold" or "threshold_from_day8"
            ? References(snapshot, anchor, catalog.Target, catalog.Warn, catalog.Crit)
            : References(snapshot, anchor, null, null, null, catalog.Baseline);
    }

    internal static IReadOnlyList<DashboardChartReference> ReadAdditionalReferences(EvidenceSnapshot snapshot,
        DateOnly cutoff, AuthorizedReportMetric? anchor, NativeCatalogEntry definition) =>
        anchor is not null && anchor.Period == cutoff && anchor.KpiId == definition.KpiId &&
        anchor.DefinitionId == definition.DefinitionId && anchor.Unit == definition.Unit
            ? References(snapshot, anchor, definition.Target, definition.Warn, definition.Crit)
            : [];

    private static IReadOnlyList<DashboardChartReference> References(EvidenceSnapshot snapshot,
        AuthorizedReportMetric anchor, string? target, string? warning, string? critical, string? baseline = null)
    {
        var references = new List<DashboardChartReference>(4);
        Add("target", target);
        Add("warning", warning);
        Add("critical", critical);
        Add("baseline", baseline);
        return references;

        void Add(string kind, string? value)
        {
            if (decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out _))
            {
                references.Add(new(kind, anchor.Period, value!, anchor.Unit,
                    anchor.DefinitionId, anchor.QueryId, snapshot.Id, anchor.Id));
            }
        }
    }

    private static ChartBuildResult BuildVerified(string id, EvidenceSnapshot snapshot, RegisteredMetricSelection selection,
        RegisteredMetricRead read, ChartPolicy policy, string type, string? definitionId, string? unit,
        string? selectionRevision = null, RegisteredMetricRead? previous = null)
    {
        var days = Days(selection);
        if (read.Outcome != "available" || read.Truncated || read.Rows.Count < days)
        {
            return Unavailable("data_unavailable");
        }
        var measure = selection.Measures[0];
        var metrics = Ordered(read);
        AuthorizedReportMetric[] prior = previous is null ? [] : Ordered(previous);
        var all = metrics.Concat(prior).ToArray();
        if (metrics.Any(metric => metric.Period < selection.PeriodStart || metric.Period > selection.PeriodEnd) ||
            metrics.Select(metric => metric.Period).Distinct().Count() != metrics.Length ||
            all.Select(metric => metric.Id).Distinct(StringComparer.Ordinal).Count() != all.Length ||
            all.Any(metric => metric.ScopeId != selection.ScopeId || metric.KpiId != measure ||
                string.IsNullOrWhiteSpace(metric.Id) || string.IsNullOrWhiteSpace(metric.QueryId) ||
                string.IsNullOrWhiteSpace(metric.DefinitionId)))
        {
            return Unavailable("invalid_lineage");
        }
        var definition = metrics[0];
        if (definitionId is not null && definitionId != definition.DefinitionId ||
            unit is not null && unit != definition.Unit ||
            all.Any(metric => metric.DimensionType is not null || metric.DimensionValue is not null ||
                metric.DefinitionId != definition.DefinitionId || metric.Unit != definition.Unit ||
                metric.Precision != definition.Precision || metric.Label != definition.Label))
        {
            return Unavailable("incompatible_shape");
        }

        var version = AuditService.HashOf(new { snapshot, selection.PeriodStart, selection.PeriodEnd,
            policy.EffectiveVersion, SelectionVersion, type, selectionRevision, Current = metrics, Previous = prior });
        var source = new ChartSource("dashboard", id, version, selection.ScopeId, snapshot.Id);
        var dates = metrics.Select(metric => metric.Period.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToArray();
        var categories = dates.Select((date, index) => new ChartCategory(date, date, index)).ToImmutableArray();
        var comparison = previous is not null;
        ImmutableArray<ChartSeriesInput> series = comparison
            ? [Series("current", "دورهٔ جاری", 0, metrics), Series("previous", "دورهٔ قبل", 1, prior)]
            : [Series(measure, definition.Label, 0, metrics)];
        var shape = type switch
        {
            "bar" => ChartResultShape.CategoryComparison,
            "grouped_bar" => ChartResultShape.AlignedComparison,
            _ => ChartResultShape.TimeSeries
        };
        var evidence = new ChartEvidence(id, source, measure, definition.Label,
            new(definition.Unit, definition.Precision), shape, categories, series,
            From: selection.PeriodStart, Through: selection.PeriodEnd, Grouping: "date", IncludesComparison: comparison);
        return ChartSpecBuilder.Build(new(type, measure, selection.PeriodStart, selection.PeriodEnd, "date",
            IncludeComparison: comparison), evidence, policy);

        ChartSeriesInput Series(string seriesId, string label, int order, AuthorizedReportMetric[] observations) =>
            new(seriesId, label, order, definition.Unit, observations.Select((metric, index) =>
                new ChartPointInput(dates[index], metric.Value,
                    new ChartLineage(metric.QueryId, metric.Id, metric.ScopeId, source.SnapshotId, version, measure)))
                .ToImmutableArray());
    }

    private static AuthorizedReportMetric[] Ordered(RegisteredMetricRead read) =>
        read.Rows.Select(row => row.Metric).OrderBy(metric => metric.Period).ToArray();

    private static int Days(RegisteredMetricSelection selection) =>
        selection.PeriodEnd.DayNumber - selection.PeriodStart.DayNumber + 1;

    private static ChartBuildResult Unavailable(string code) => new("unavailable", null, code);
}
