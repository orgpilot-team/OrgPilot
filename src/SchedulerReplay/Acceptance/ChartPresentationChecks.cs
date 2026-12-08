using System.Collections.Immutable;
using System.Text.Json;
using OrgPilot.ChartPresentation.Building;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.Acceptance;

internal static class ChartPresentationChecks
{
    internal static void Run()
    {
        var count = 0;
        void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidDataException(message);
            count++;
        }

        var source = new ChartSource("report", "report-1", "version-1", "unit-1", "snapshot-1");
        var lineage = new ChartLineage("query-1", "evidence-1", source.ScopeRef, source.SnapshotId,
            source.Version, "sales");
        var categories = ImmutableArray.Create(new ChartCategory("d2", "روز دوم", 2),
            new ChartCategory("d1", "روز اول", 1));
        var points = ImmutableArray.Create(new ChartPointInput("d2", null, lineage),
            new ChartPointInput("d1", 9007199254740993.125m, lineage, "۹۰۰۷۱۹۹۲۵۴۷۴۰۹۹۳٫۱۲۵"));
        var series = new ChartSeriesInput("sales", "فروش", 0, "IRR", points);
        var evidence = new ChartEvidence("chart-1", source, "sales", "روند فروش",
            new ChartAxis("IRR", 3), ChartResultShape.TimeSeries, categories, [series]);
        var intent = new ChartIntent("line", "sales");
        var policy = new ChartPolicy();
        var result = ChartSpecBuilder.Build(intent, evidence, policy);
        var chart = result.Chart ?? throw new InvalidDataException("Approved input must produce a chart.");
        Check(result.State == "available" && chart.Series[0].Points[0].CategoryId == "d1" &&
            chart.Series[0].Points[0].Value == 9007199254740993.125m, "Exact value and evidence order are preserved.");
        Check(chart.Series[0].Points[1].Value is null, "A missing value remains null.");
        Check(chart.Series[0].Points[0].Lineage == lineage, "Lineage is preserved.");
        var reversed = evidence with { Categories = [.. categories.Reverse()],
            Series = [series with { Points = [.. points.Reverse()] }] };
        var second = ChartSpecBuilder.Build(intent, reversed, policy).Chart!;
        Check(ChartSpecSerializer.Serialize(chart).SequenceEqual(ChartSpecSerializer.Serialize(second)),
            "Deterministic output is independent of input enumeration.");
        using var json = JsonDocument.Parse(ChartSpecSerializer.Serialize(chart));
        var wirePoints = json.RootElement.GetProperty("series")[0].GetProperty("points");
        Check(wirePoints[0].GetProperty("value").GetString() == "9007199254740993.125" &&
            wirePoints[1].GetProperty("value").ValueKind == JsonValueKind.Null, "Wire numbers preserve precision and null.");
        Check(ChartSpecBuilder.Build(intent with { Type = "echarts-custom" }, evidence, policy).Code == "unsupported_type",
            "Unknown types are rejected.");
        Check(ChartSpecBuilder.Build(intent, evidence, policy with { MaxPointsPerSeries = 1 }).Code == "chart_limit",
            "Oversized charts are rejected without truncation.");
        Check(ChartSpecBuilder.Build(intent, evidence with { Series = [series with {
            Points = [points[0], points[1] with { Lineage = lineage with { ScopeRef = "other" } }] }] }, policy)
            .Code == "invalid_lineage", "Cross-scope evidence is rejected.");
        Check(ChartSpecBuilder.Build(intent, evidence with { Series = [series with {
            Points = [points[0], points[1] with { Lineage = lineage with { SnapshotId = "other" } }] }] }, policy)
            .Code == "invalid_lineage", "Cross-snapshot evidence is rejected.");
        Check(ChartSpecBuilder.Build(intent with { Type = "donut" }, evidence, policy).Code == "incompatible_shape",
            "A time series is not automatically converted to a donut.");
        var response = new PresentationResponse<string>("1.0", "report", source.Version, source.ScopeRef,
            "available", "متن معتبر", [chart], []);
        Check(ChartSpecValidator.ValidateResponse(response, policy) is null, "Valid response passes.");
        Check(ChartSpecValidator.ValidateResponse(response with { ScopeRef = "other" }, policy) == "invalid_response",
            "Mismatched response scope is rejected.");
        Check(ChartSpecValidator.ValidateResponse(response with { Charts = [], UnavailableCharts =
            [new ChartUnavailable("chart-1", "chart_limit", "نمودار در دسترس نیست")] }, policy) is null,
            "Explicit chart failure can preserve validated content.");
        Check(ChartSpecValidator.ValidateResponse(response with { Charts = [chart, chart] }, policy) == "invalid_response",
            "Duplicate chart identifiers are rejected.");
        Console.WriteLine($"Chart presentation: {count} checks passed.");
    }
}
