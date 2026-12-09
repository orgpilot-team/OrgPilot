using System.Collections.Immutable;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.ChartPresentation.Building;

/// <summary>Pure projection of approved typed values. Does not query, aggregate, authorize or generate evidence.</summary>
public static class ChartSpecBuilder
{
    public static ChartBuildResult Build(ChartIntent intent, ChartEvidence evidence, ChartPolicy policy)
    {
        policy.Validate();
        if (!ChartSpecValidator.Supports(intent.Type))
        {
            return Unavailable("unsupported_type");
        }
        if (!ChartSpecValidator.Reference(intent.MeasureRef) || intent.MeasureRef != evidence.MeasureRef ||
            intent.From is { } from && intent.Through is { } through && from > through ||
            intent.Grouping is not null && !ChartSpecValidator.Reference(intent.Grouping) ||
            !ChartSpecValidator.Compatible(intent.Type, evidence.Shape) ||
            intent.From != evidence.From || intent.Through != evidence.Through ||
            intent.Grouping != evidence.Grouping || intent.IncludeComparison != evidence.IncludesComparison)
        {
            return Unavailable("incompatible_shape");
        }
        if (evidence.Source is null || evidence.Axis is null ||
            evidence.Categories.IsDefault || evidence.Series.IsDefault ||
            evidence.Categories.Any(c => c is null) || evidence.Series.Any(s => s is null))
        {
            return Unavailable("invalid_chart");
        }
        if (evidence.Categories.IsEmpty || evidence.Series.IsEmpty)
        {
            return Unavailable("data_unavailable");
        }
        if (evidence.Categories.Length > policy.MaxCategories || evidence.Series.Length > policy.MaxSeries ||
            evidence.Series.Any(s => !s.Points.IsDefault && s.Points.Length > policy.MaxPointsPerSeries) ||
            evidence.Series.Sum(s => s.Points.IsDefault ? 0L : s.Points.Length) > policy.MaxPointsPerChart)
        {
            return Unavailable("chart_limit");
        }
        if (evidence.Categories.Any(c => !ChartSpecValidator.Reference(c.Id)) ||
            evidence.Series.Any(s => !ChartSpecValidator.Reference(s.Id)) ||
            evidence.Categories.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != evidence.Categories.Length ||
            evidence.Categories.Select(c => c.Order).Distinct().Count() != evidence.Categories.Length ||
            evidence.Series.Select(s => s.Id).Distinct(StringComparer.Ordinal).Count() != evidence.Series.Length ||
            evidence.Series.Select(s => s.Order).Distinct().Count() != evidence.Series.Length)
        {
            return Unavailable("invalid_chart");
        }

        var categories = evidence.Categories.OrderBy(c => c.Order).ToImmutableArray();
        var series = ImmutableArray.CreateBuilder<ChartSeries>(evidence.Series.Length);
        foreach (var input in evidence.Series.OrderBy(s => s.Order))
        {
            if (input.Points.IsDefaultOrEmpty || input.Points.Length != categories.Length ||
                input.Points.Any(p => p is null || !ChartSpecValidator.Reference(p.CategoryId) ||
                    !ChartSpecValidator.ValidLineage(p.Lineage, evidence.Source, evidence.MeasureRef)) ||
                input.Points.Select(p => p.CategoryId).Distinct(StringComparer.Ordinal).Count() != input.Points.Length)
            {
                return Unavailable("invalid_lineage");
            }

            var byCategory = input.Points.ToDictionary(p => p.CategoryId, StringComparer.Ordinal);
            if (categories.Any(c => !byCategory.ContainsKey(c.Id)))
            {
                return Unavailable("incompatible_shape");
            }
            var ordered = categories.Select(c => byCategory[c.Id])
                .Select(p => new ChartPoint(p.CategoryId, p.Value, p.Lineage, p.DisplayText)).ToImmutableArray();
            series.Add(new ChartSeries(input.Id, input.LabelFa, input.Order, input.Unit, ordered));
        }

        if (intent.IncludeTarget && evidence.Target is null)
        {
            return Unavailable("data_unavailable");
        }
        ChartTargetSpec? target = null;
        if (intent.IncludeTarget && evidence.Target is { } approved)
        {
            target = new ChartTargetSpec(approved.Id, approved.LabelFa, approved.Value, approved.Unit,
                approved.Lineage, approved.DisplayText);
        }
        var source = evidence.Source;
        var chart = new ChartSpec(ChartSpecValidator.SchemaVersion, policy.EffectiveVersion, evidence.ChartId,
            source.Kind, source.Id, source.Version, source.ScopeRef, source.SnapshotId,
            intent.Type, evidence.MeasureRef, evidence.TitleFa, evidence.Axis.Unit, evidence.Axis, categories, series.MoveToImmutable(), target);
        return ChartSpecValidator.Validate(chart, policy) is { } error
            ? Unavailable(error)
            : new ChartBuildResult("available", chart);
    }

    private static ChartBuildResult Unavailable(string code) => new("unavailable", null, code);
}
