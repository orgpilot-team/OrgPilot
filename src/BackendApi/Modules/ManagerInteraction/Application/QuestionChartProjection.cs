using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.ChartPresentation.Building;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

/// <summary>Projects the exact rows of an already validated scoped answer, not model output.
/// Definitions must be independently obtained under the same snapshot and metric grant.</summary>
internal static class QuestionChartProjection
{
    internal static ChartBuildResult Build(ChartIntent intent, ChartSource source, ScopedQuestionAnswer answer,
        Guid queryId, IReadOnlyDictionary<string, ScopedReportDefinition> definitions,
        DateOnly cutoff, ChartPolicy policy)
    {
        policy.Validate();
        if (source.Kind != "answer" || source.Id != answer.QuestionId || queryId == Guid.Empty ||
            answer.AnswerStatus != "answered" || answer.Rows is not { Count: > 0 } rows)
        {
            return Unavailable("data_unavailable");
        }
        if (!ChartSpecValidator.Supports(intent.Type))
        {
            return Unavailable("unsupported_type");
        }
        // Only an aligned single measure with a known unit can be established by this adapter.
        // No inferred totals, cross-measure joins, targets, or comparison data.
        if (intent.Type is not ("line" or "bar") || intent.IncludeTarget || intent.IncludeComparison)
        {
            return Unavailable("incompatible_shape");
        }
        if (rows.Count > policy.MaxCategories || rows.Count > policy.MaxPointsPerSeries ||
            rows.Count > policy.MaxPointsPerChart)
        {
            return Unavailable("chart_limit");
        }

        var points = new List<(string Category, DateOnly Date, decimal? Value, string QueryRef)>();
        ScopedReportDefinition? definition = null;
        string? grouping = null;
        foreach (var row in rows)
        {
            if (!row.TryGetValue("query_id", out var receipt) ||
                receipt.ValueKind != JsonValueKind.String || !receipt.TryGetGuid(out var id) || id != queryId ||
                Text(row, "measure") != intent.MeasureRef ||
                row.ContainsKey("scope_id") && Text(row, "scope_id") != source.ScopeRef ||
                Text(row, "source_query_id") is not { } queryRef ||
                !definitions.TryGetValue(queryRef, out var metadata) ||
                metadata.ScopeId != source.ScopeRef || metadata.KpiId != intent.MeasureRef ||
                string.IsNullOrWhiteSpace(metadata.Unit) ||
                !DateOnly.TryParseExact(Text(row, "period"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date) || date > cutoff ||
                !row.TryGetValue("value", out var value))
            {
                return Unavailable("invalid_lineage");
            }

            if (definition is not null && (metadata.DefinitionId != definition.DefinitionId ||
                metadata.Unit != definition.Unit || metadata.Precision != definition.Precision ||
                metadata.Name != definition.Name))
            {
                return Unavailable("incompatible_shape");
            }
            definition ??= metadata;

            decimal? numeric = null;
            if (value.ValueKind != JsonValueKind.Null)
            {
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out var exact))
                {
                    return Unavailable("invalid_chart");
                }
                numeric = exact;
            }

            string category;
            if (intent.Type == "line")
            {
                if (Text(row, "dimension_type") is not null || Text(row, "dimension_value") is not null)
                {
                    return Unavailable("incompatible_shape");
                }
                category = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                grouping = "date";
            }
            else
            {
                var dimension = Text(row, "dimension_type");
                if (dimension is not ("channel" or "category" or "city") ||
                    Text(row, "dimension_value") is not { } dimensionValue ||
                    grouping is not null && grouping != dimension ||
                    points.Count > 0 && points[0].Date != date)
                {
                    return Unavailable("incompatible_shape");
                }
                grouping = dimension;
                category = dimensionValue;
            }
            if (intent.From is { } from && date < from || intent.Through is { } through && date > through)
            {
                return Unavailable("incompatible_shape");
            }
            points.Add((category, date, numeric, queryRef));
        }

        if (definition is null || points.Count < 2 ||
            points.Select(point => point.Category).Distinct(StringComparer.Ordinal).Count() != points.Count ||
            intent.Grouping is not null && intent.Grouping != grouping)
        {
            return Unavailable("incompatible_shape");
        }

        var ordered = points.OrderBy(point => point.Category, StringComparer.Ordinal).ToArray();
        var categories = ordered.Select((point, index) => new ChartCategory(point.Category, point.Category, index))
            .ToImmutableArray();
        // The receipt identifies the actual scoped read; the registered query identifies
        // the source result. Neither is provided by the untrusted intent.
        var series = ordered.Select(point => new ChartPointInput(point.Category, point.Value,
            new ChartLineage(queryId.ToString(), point.QueryRef, source.ScopeRef, source.SnapshotId,
                source.Version, intent.MeasureRef))).ToImmutableArray();
        var evidence = new ChartEvidence("answer-chart/" + intent.MeasureRef, source, intent.MeasureRef,
            definition.Name, new ChartAxis(definition.Unit, definition.Precision),
            intent.Type == "line" ? ChartResultShape.TimeSeries : ChartResultShape.CategoryComparison,
            categories, [new ChartSeriesInput(intent.MeasureRef, definition.Name, 0, definition.Unit, series)],
            From: intent.From, Through: intent.Through, Grouping: intent.Grouping);
        return ChartSpecBuilder.Build(intent, evidence, policy);
    }

    private static string? Text(IReadOnlyDictionary<string, JsonElement> row, string name) =>
        row.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;

    private static ChartBuildResult Unavailable(string code) => new("unavailable", null, code);
}
