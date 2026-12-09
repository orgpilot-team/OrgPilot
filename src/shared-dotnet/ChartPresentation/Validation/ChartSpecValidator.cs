using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;

namespace OrgPilot.ChartPresentation.Validation;

public static class ChartSpecValidator
{
    public const string SchemaVersion = "1.0";

    public static bool Supports(string type) => type is "line" or "bar" or "grouped_bar" or "stacked_bar" or "donut";

    public static bool Compatible(string type, ChartResultShape shape) => (type, shape) switch
    {
        ("line", ChartResultShape.TimeSeries) => true,
        ("bar", ChartResultShape.CategoryComparison) => true,
        ("grouped_bar", ChartResultShape.AlignedComparison) => true,
        ("stacked_bar", ChartResultShape.AdditiveComponents) => true,
        ("donut", ChartResultShape.PartsOfWhole) => true,
        _ => false
    };

    internal static bool Text(string? value, int limit) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit && !value.Any(char.IsControl);

    internal static bool Reference(string? value) => Text(value, 256);

    internal static bool ValidLineage(ChartLineage? lineage, ChartSource source, string measureRef) =>
        lineage is not null && Reference(lineage.QueryId) && Reference(lineage.EvidenceRef) &&
        lineage.ScopeRef == source.ScopeRef && lineage.SnapshotId == source.SnapshotId &&
        lineage.SourceVersion == source.Version && lineage.MeasureRef == measureRef;

    public static string? Validate(ChartSpec chart, ChartPolicy policy)
    {
        policy.Validate();
        if (chart.SchemaVersion != SchemaVersion || chart.PolicyVersion != policy.EffectiveVersion)
        {
            return "unsupported_version";
        }
        if (!Supports(chart.Type))
        {
            return "unsupported_type";
        }
        if (chart.SourceKind is not ("report" or "answer" or "dashboard" or "workflow") ||
            !Reference(chart.ChartId) || !Reference(chart.SourceId) || !Reference(chart.SourceVersion) ||
            !Reference(chart.ScopeRef) || !Reference(chart.SnapshotId) ||
            !Text(chart.TitleFa, policy.MaxLabelLength) || !Reference(chart.Unit) || !Reference(chart.MeasureRef) ||
            chart.Axis is null || chart.Axis.Unit != chart.Unit || chart.Axis.DisplayPrecision is < 0 or > 28 ||
            chart.Categories.IsDefaultOrEmpty || chart.Series.IsDefaultOrEmpty)
        {
            return "invalid_chart";
        }
        if (chart.Categories.Length > policy.MaxCategories || chart.Series.Length > policy.MaxSeries)
        {
            return "chart_limit";
        }
        if (chart.Categories.Any(c => c is null || !Reference(c.Id) || !Text(c.LabelFa, policy.MaxLabelLength)) ||
            chart.Categories.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != chart.Categories.Length ||
            chart.Categories.Select(c => c.Order).Distinct().Count() != chart.Categories.Length ||
            !chart.Categories.Select(c => c.Order).SequenceEqual(chart.Categories.Select(c => c.Order).Order()) ||
            chart.Series.Any(s => s is null || !Reference(s.Id) || !Text(s.LabelFa, policy.MaxLabelLength) ||
                s.Unit != chart.Unit || s.Points.IsDefaultOrEmpty) ||
            chart.Series.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != chart.Series.Length ||
            chart.Series.Select(s => s.Order).Distinct().Count() != chart.Series.Length ||
            !chart.Series.Select(s => s.Order).SequenceEqual(chart.Series.Select(s => s.Order).Order()))
        {
            return "invalid_chart";
        }
        if (chart.Type is "bar" or "donut" && chart.Series.Length != 1 ||
            chart.Type is "grouped_bar" or "stacked_bar" && chart.Series.Length < 2)
        {
            return "incompatible_shape";
        }
        var source = new ChartSource(chart.SourceKind, chart.SourceId, chart.SourceVersion, chart.ScopeRef, chart.SnapshotId);
        var categoryIds = chart.Categories.Select(c => c.Id).ToArray();
        long points = 0;
        var references = new HashSet<ChartLineage>();
        foreach (var series in chart.Series)
        {
            if (series.Points.Length > policy.MaxPointsPerSeries ||
                (points += series.Points.Length) > policy.MaxPointsPerChart)
            {
                return "chart_limit";
            }
            if (series.Points.Any(p => p is null || p.Lineage is null) ||
                !series.Points.Select(p => p.CategoryId).SequenceEqual(categoryIds, StringComparer.Ordinal))
            {
                return "invalid_chart";
            }
            foreach (var point in series.Points)
            {
                if (!ValidLineage(point.Lineage, source, chart.MeasureRef) ||
                    point.DisplayText is not null && !Text(point.DisplayText, policy.MaxLabelLength))
                {
                    return "invalid_lineage";
                }
                references.Add(point.Lineage);
                if (chart.Type is "donut" or "stacked_bar" && point.Value is null ||
                    chart.Type == "donut" && point.Value < 0)
                {
                    return "incompatible_shape";
                }
            }
        }
        if (chart.Type == "donut" && !chart.Series[0].Points.Any(p => p.Value > 0))
        {
            return "incompatible_shape";
        }
        if (chart.TargetLine is { } target)
        {
            if (chart.Type is "donut" or "stacked_bar" || !Reference(target.Id) ||
                !Text(target.LabelFa, policy.MaxLabelLength) || target.Unit != chart.Unit ||
                !ValidLineage(target.Lineage, source, chart.MeasureRef) ||
                target.DisplayText is not null && !Text(target.DisplayText, policy.MaxLabelLength))
            {
                return "invalid_target";
            }
            references.Add(target.Lineage);
        }
        if (references.Count > policy.MaxLineageReferences ||
            ChartSpecSerializer.Serialize(chart).Length > policy.MaxChartResponseBytes)
        {
            return "chart_limit";
        }
        return null;
    }

    /// <summary>Validate a persisted bundle against caller-supplied, already authorized evidence identity.
    /// The caller still owns authorization and independent verification of the actual source values.</summary>
    public static string? ValidateBundle(ChartBundle bundle, ChartSource source, string evidenceRef,
        IReadOnlySet<string> authorizedQueryIds)
    {
        if (bundle.Policy is null || !Reference(evidenceRef))
        {
            return "invalid_lineage";
        }
        var response = new PresentationResponse<string?>(SchemaVersion, source.Kind, source.Id,
            source.Version, source.ScopeRef, source.SnapshotId, "available", null,
            bundle.Charts, bundle.UnavailableCharts);
        if (ValidateResponse(response, bundle.Policy) is { } error)
        {
            return error;
        }

        bool Matches(ChartLineage lineage) => lineage.EvidenceRef == evidenceRef &&
            authorizedQueryIds.Contains(lineage.QueryId);

        foreach (var chart in bundle.Charts)
        {
            if (chart.Series.Any(series => series.Points.Any(point => !Matches(point.Lineage))) ||
                chart.TargetLine is { } target && !Matches(target.Lineage))
            {
                return "invalid_lineage";
            }
        }
        return null;
    }

    public static string? ValidateResponse<TContent>(PresentationResponse<TContent> response, ChartPolicy policy)
    {
        policy.Validate();
        if (response.SchemaVersion != SchemaVersion ||
            response.ContentType is not ("report" or "answer" or "dashboard" or "workflow") ||
            !Reference(response.ContentId) || !Reference(response.ContentVersion) || !Reference(response.ScopeRef) || !Reference(response.SnapshotId) ||
            response.Status is not ("available" or "incomplete" or "unavailable" or "forbidden" or "failed") ||
            response.Charts.IsDefault || response.UnavailableCharts.IsDefault)
        {
            return "invalid_response";
        }
        if (response.Status == "forbidden" && response.Content is not null ||
            response.Status is "forbidden" or "unavailable" or "failed" && response.Charts.Length != 0)
        {
            return "invalid_response";
        }
        if (response.Charts.Length + (long)response.UnavailableCharts.Length > policy.MaxCharts)
        {
            return "chart_limit";
        }
        foreach (var chart in response.Charts)
        {
            if (chart is null || chart.SourceKind != response.ContentType ||
                chart.SourceId != response.ContentId || chart.SourceVersion != response.ContentVersion ||
                chart.ScopeRef != response.ScopeRef || chart.SnapshotId != response.SnapshotId)
            {
                return "invalid_response";
            }
            if (Validate(chart, policy) is { } error)
            {
                return error;
            }
        }
        if (response.UnavailableCharts.Any(c => c is null || !Reference(c.ChartId) ||
                !Reference(c.Code) || !Text(c.MessageFa, policy.MaxLabelLength)) ||
            response.Charts.Select(c => c.ChartId).Concat(response.UnavailableCharts.Select(c => c.ChartId))
                .Distinct(StringComparer.Ordinal).Count() != response.Charts.Length + response.UnavailableCharts.Length)
        {
            return "invalid_response";
        }
        // Bound the chart portion without serializing or dropping independently validated content.
        var bytes = ChartSpecSerializer.SerializeChartSection(response.Charts, response.UnavailableCharts).Length;
        return bytes > policy.MaxChartResponseBytes ? "chart_limit" : null;
    }
}
