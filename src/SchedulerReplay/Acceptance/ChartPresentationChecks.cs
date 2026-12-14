using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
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
            {
                throw new InvalidDataException(message);
            }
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
        var response = new PresentationResponse<string>("1.0", "report", source.Id, source.Version, source.ScopeRef, source.SnapshotId,
            "available", "متن معتبر", [chart], []);
        Check(ChartSpecValidator.ValidateResponse(response, policy) is null, "Valid response passes.");
        Check(ChartSpecValidator.ValidateResponse(response with { ScopeRef = "other" }, policy) == "invalid_response",
            "Mismatched response scope is rejected.");
        Check(ChartSpecValidator.ValidateResponse(response with { Charts = [], UnavailableCharts =
            [new ChartUnavailable("chart-1", "chart_limit", "نمودار در دسترس نیست")] }, policy) is null,
            "Explicit chart failure can preserve validated content.");
        Check(ChartSpecValidator.ValidateResponse(response with { Charts = [chart, chart] }, policy) == "invalid_response",
            "Duplicate chart identifiers are rejected.");
        Check(ChartSpecBuilder.Build(intent with { From = new DateOnly(2026, 1, 1) }, evidence, policy).Code
            == "incompatible_shape", "Requested range must match approved typed evidence.");
        Check(ChartSpecBuilder.Build(intent with { IncludeTarget = true }, evidence, policy).Code == "data_unavailable",
            "A requested target cannot be invented.");
        Check(ChartSpecValidator.Validate(chart, policy with { MaxPointsPerSeries = 100 }) == "unsupported_version",
            "Effective policy bounds are pinned by version.");
        Check(ChartSpecValidator.ValidateResponse(response with { ContentId = "another-report" }, policy)
            == "invalid_response", "A chart cannot move to another report.");
        Check(ChartSpecValidator.ValidateResponse(response with { SnapshotId = "other" }, policy)
            == "invalid_response", "A chart cannot move to another snapshot.");
        Check(ChartSpecValidator.ValidateResponse(response with { Status = "forbidden", Charts = [] }, policy)
            == "invalid_response", "Forbidden responses must not include validated business content.");
        var completeSeries = series with { Points = [points[0] with { Value = 2m }, points[1]] };
        var bar = evidence with { Shape = ChartResultShape.CategoryComparison, Series = [completeSeries] };
        Check(ChartSpecBuilder.Build(intent with { Type = "bar" }, bar, policy).State == "available",
            "A bounded category comparison is supported.");
        var pair = ImmutableArray.Create(completeSeries with { Id = "b", Order = 2 }, completeSeries);
        Check(ChartSpecBuilder.Build(intent with { Type = "grouped_bar" },
            evidence with { Shape = ChartResultShape.AlignedComparison, Series = pair }, policy)
            .Chart?.Series[0].Id == "sales", "Grouped series are ordered by approved ordinal.");
        Check(ChartSpecBuilder.Build(intent with { Type = "stacked_bar" },
            evidence with { Shape = ChartResultShape.AdditiveComponents, Series = pair }, policy).State == "available",
            "An approved additive shape is supported.");
        Check(ChartSpecBuilder.Build(intent with { Type = "donut" },
            bar with { Shape = ChartResultShape.PartsOfWhole }, policy).State == "available",
            "A nonnegative approved whole is supported.");
        Check(ChartSpecBuilder.Build(intent with { Type = "donut" },
            bar with { Shape = ChartResultShape.PartsOfWhole, Series = [series] }, policy).Code
            == "incompatible_shape", "A missing component cannot be fabricated into a whole.");
        var bundle = new ChartBundle(policy, [chart], []);
        var allowedQueries = new HashSet<string>(StringComparer.Ordinal) { "query-1" };
        Check(ChartSpecValidator.ValidateBundle(bundle, source, "evidence-1", allowedQueries) is null,
            "A bundle must match the caller's pinned source and authorized query identifiers.");
        Check(ChartSpecValidator.ValidateBundle(bundle, source, "other-evidence", allowedQueries) == "invalid_lineage",
            "A chart cannot be attached to another evidence package.");
        Check(ChartSpecValidator.ValidateBundle(bundle, source, "evidence-1",
            new HashSet<string>(StringComparer.Ordinal) { "different-query" }) == "invalid_lineage",
            "Structurally valid charts with an unrelated query are rejected.");
        Check(ChartSpecValidator.ValidateBundle(bundle, source with { Version = "version-2" },
            "evidence-1", allowedQueries) == "invalid_response",
            "A stored bundle cannot be moved to a restated report version.");
        var invalidTarget = chart with { TargetLine = new ChartTargetSpec("target", "هدف", 5m,
            chart.Unit, lineage with { QueryId = "foreign-target" }) };
        Check(ChartSpecValidator.ValidateBundle(bundle with { Charts = [invalidTarget] }, source,
            "evidence-1", allowedQueries) == "invalid_lineage",
            "Target references must belong to the same authorized evidence set.");
        var recovered = ChartSpecSerializer.DeserializeBundle(
            System.Text.Encoding.UTF8.GetString(ChartSpecSerializer.SerializeBundle(bundle)));
        Check(ChartSpecValidator.ValidateBundle(recovered, source, "evidence-1", allowedQueries) is null &&
            recovered.Charts[0].Series[0].Points[0].Value == 9007199254740993.125m &&
            recovered.Charts[0].Series[0].Points[1].Value is null,
            "Persisted bundle round-trip retains the exact independent value and missing point.");
        ReportChartPolicyChecks.Run();
        CheckDashboardHistorySnapshotPins(Check);
        CheckDashboardHistory(Check);
        CheckDashboardOrders(Check);
        CheckDashboardChartSelection(Check);
        Console.WriteLine($"Chart presentation: {count} checks passed.");
    }

    private static void CheckDashboardChartSelection(Action<bool, string> check)
    {
        check(DashboardHistoryChart.SelectRegisteredType("K_SAL_B2C_REV", "day", null) == "bar" &&
            DashboardHistoryChart.SelectRegisteredType("K_DIG_SPEND", "day", null, comparison: true) == "grouped_bar" &&
            DashboardHistoryChart.SelectRegisteredType("K_ORG_NET_REV", "day", "sum_exact_revenue") == "line" &&
            DashboardHistoryChart.SelectRegisteredType("K_ORG_FRT_MED", "day", null) == "line" &&
            DashboardHistoryChart.SelectRegisteredType("K_ORG_REV_MTD_ATTAIN", "month-to-date", null) == "line" &&
            DashboardHistoryChart.SelectRegisteredType("K_ENT_WINRATE_30D", "rolling30", null) == "line" &&
            DashboardHistoryChart.SelectRegisteredType("K_RSP_TICKETS_BY_CAT", "day", "sum_daily_counts", isScalar: false) is null &&
            DashboardHistoryChart.SelectRegisteredType("K_UNSUPPORTED", "unknown", null) is null,
            "The verified result window selects the recipe and withholds unsupported shapes.");

        var through = new DateOnly(2026, 11, 30);
        var from = through.AddDays(-13);
        var snapshot = new EvidenceSnapshot("snapshot-support", "organization-v1", "access-policy-v1");
        var access = new DashboardAccessContext(ManagementRole.UnitManager, ManagedScopeType.Unit, "U_SUP", snapshot, []);
        var selection = new RegisteredMetricSelection("U_SUP", ["K_SUP_BACKLOG"], from, through, null, null, 14);
        RegisteredMetricRead Read(RegisteredMetricSelection window, int shift = 0) => new(Guid.NewGuid(), "available",
            Enumerable.Range(0, window.Limit).Select(day => new VerifiedMetricEvidence(new AuthorizedReportMetric(
                $"point-{window.PeriodStart.DayNumber + day}", window.ScopeId, window.Measures[0],
                window.PeriodStart.AddDays(day), null, null, day + shift, "backlog-query",
                "backlog-definition", "count", 0, "Backlog"), [])).ToArray(), false);
        var read = Read(selection);
        var catalog = new DashboardCatalogEntry(selection.Measures[0], "backlog-definition", "Backlog", "count",
            -1, "threshold", "day", "20", "30", "40", from, "available", null, "backlog-query");
        var previousSelection = DashboardPeriodComparison.PreviousWindow(selection);
        var chart = DashboardHistoryChart.Build(access, through, selection, read, new(), catalog,
            "period_end_snapshot", previousSelection, Read(previousSelection)).Chart;
        check(chart is { Type: "line", Series.Length: 2, Categories.Length: 14 } &&
            DashboardHistoryChart.Present(chart, "period_end_snapshot", []) is { Interpolation: "step", Fill: "none" } &&
            DashboardHistoryChart.ReadReferences(snapshot, through, read.Rows[^1].Metric, catalog).Count == 0,
            "Verified stock observations use steps, support equal-window line comparison and omit inactive thresholds.");

        var native = new NativeCatalogEntry("P_FUTURE_DAILY", "backlog-definition", "Backlog", "count", 0, "20", "30", "40");
        var nativeSelection = selection with { Measures = [native.KpiId] };
        var change = new SharedVisualizationChange(native.KpiId, native.DefinitionId,
            new("certified-definition", "certified-receipt", "U_SUP"), "bar", null, snapshot.OrganizationVersion, snapshot.PolicyVersion);
        var approval = ("approved", change);
        var accepted = SharedVisualizationReader.Resolve(native.KpiId, native.DefinitionId, snapshot.PolicyVersion, approval);
        check(accepted is { ChartType: "bar", Version: "approved" } &&
            SharedVisualizationReader.Resolve(native.KpiId, "next-definition", snapshot.PolicyVersion, approval)
                is { ChartType: "line", Version: null, BaseVersion: "approved" } &&
            SharedVisualizationReader.Resolve(native.KpiId, native.DefinitionId, "next-policy", approval)
                is { ChartType: "line", Version: null, BaseVersion: "approved" } &&
            SharedVisualizationReader.Resolve(native.KpiId, native.DefinitionId, snapshot.PolicyVersion, null)
                is { ChartType: "line", Version: null, BaseVersion: null },
            "A new native KPI defaults to line and applies only definition- and policy-compatible approvals.");
        var nativeRead = Read(nativeSelection, shift: -1);
        var nativeChart = DashboardHistoryChart.BuildAdditional(snapshot, nativeSelection,
            nativeRead, new(), native, accepted.ChartType, accepted.Version);
        check(nativeChart.Chart is { Type: "bar" } signed &&
            signed.Series[0].Points[0].Value == -1 &&
            DashboardHistoryChart.Present(signed, null, []) is { Fill: "none", Interpolation: "linear" },
            "An approved native bar preserves signed source observations.");
        var nativeReferences = DashboardHistoryChart.ReadAdditionalReferences(snapshot, through, nativeRead.Rows[^1].Metric, native);
        check(nativeReferences.Select(reference => (reference.Kind, reference.Value)).SequenceEqual(
                [("target", "20"), ("warning", "30"), ("critical", "40")]) &&
            nativeReferences.All(reference => reference.Date == through && reference.DefinitionId == native.DefinitionId &&
                reference.SnapshotId == snapshot.Id && reference.EvidenceRef == nativeRead.Rows[^1].Metric.Id) &&
            DashboardHistoryChart.ReadAdditionalReferences(snapshot, through, nativeRead.Rows[^2].Metric, native).Count == 0,
            "Native reference values bind to the exact cutoff, definition, evidence item and snapshot.");
    }

    private static void CheckDashboardOrders(Action<bool, string> check)
    {
        const string measure = "K_ORG_ORDERS";
        var through = new DateOnly(2026, 11, 30);
        var from = through.AddDays(-6);
        var snapshot = new EvidenceSnapshot("snapshot-orders", "organization-v1", "access-policy-v1");
        var access = new DashboardAccessContext(ManagementRole.SeniorManager, ManagedScopeType.Organization,
            "ORG", snapshot, []);
        var selection = new RegisteredMetricSelection("ORG", [measure], from, through, null, null, 7);
        RegisteredMetricRead Read(DateOnly start) => new(Guid.NewGuid(), "available",
            Enumerable.Range(0, 7).Select(day => new VerifiedMetricEvidence(new AuthorizedReportMetric(
                $"point-{start.DayNumber + day}", "ORG", measure, start.AddDays(day), null, null, day,
                "orders-query", "orders-definition", "count", 0, "Orders"), [])).Reverse().ToArray(), false);
        var current = Read(from);
        var chart = DashboardHistoryChart.Build(access, through, selection, current, new()).Chart;
        check(chart is { Type: "bar", Categories.Length: 7, Series.Length: 1 } &&
            chart.Series[0].Points[0] is { Value: 0, Lineage.QueryId: "orders-query" },
            "Seven verified daily Orders observations produce ordered columns and preserve zero.");

        var previousSelection = DashboardPeriodComparison.PreviousWindow(selection);
        var previous = Read(previousSelection.PeriodStart);
        var comparison = DashboardHistoryChart.Build(access, through, selection, current, new(),
            previousSelection: previousSelection, previous: previous).Chart;
        check(comparison is { Type: "grouped_bar", Categories.Length: 7, Series.Length: 2 } &&
            comparison.Series.Select(series => series.Id).SequenceEqual(["current", "previous"]) &&
            comparison.Series[1].Points.Zip(previous.Rows.Reverse(), (point, row) =>
                point.Lineage.SnapshotId == snapshot.Id && point.Lineage.EvidenceRef == row.Metric.Id &&
                point.Lineage.QueryId == row.Metric.QueryId && point.Value == row.Metric.Value).All(match => match),
            "Grouped Orders compare two equal windows with exact point lineage and values.");
        check(DashboardHistoryChart.Build(access, through, selection, current, new(),
                previousSelection: previousSelection, previous: previous with { Rows = previous.Rows.Skip(1).ToArray() })
                is { Chart: null, Code: "incomplete" } &&
            DashboardHistoryChart.Build(access, through, selection, current, new(),
                previousSelection: previousSelection, previous: previous with
                {
                    Rows = [previous.Rows[0] with { Metric = previous.Rows[0].Metric with { Unit = "%" } },
                        .. previous.Rows.Skip(1)]
                }) is { Chart: null, Code: "non_comparable" },
            "Missing observations or conflicting units prevent grouped chart delivery.");

        var anchor = current.Rows.Single(row => row.Metric.Period == through).Metric;
        var catalog = new DashboardCatalogEntry(measure, anchor.DefinitionId, anchor.Label, anchor.Unit,
            1, "dow_baseline:30", "day", null, null, null, from, "available", "normal", anchor.QueryId, "4.50");
        var references = DashboardHistoryChart.ReadReferences(snapshot, through, anchor, catalog);
        check(references is [{ Kind: "baseline", Value: "4.50" } reference] && reference.Date == through &&
            reference.EvidenceRef == anchor.Id && reference.SourceQueryId == anchor.QueryId &&
            reference.DefinitionId == anchor.DefinitionId && reference.SnapshotId == snapshot.Id &&
            DashboardHistoryChart.ReadReferences(snapshot, through.AddDays(1), anchor, catalog).Count == 0 &&
            DashboardHistoryChart.ReadReferences(snapshot, through, anchor, catalog with { SourceQueryId = "other" }).Count == 0,
            "A baseline reference is exact, dated and bound to matching verified cutoff evidence.");

        if (OpenApiWireChecks.Enabled && comparison is not null)
        {
            var response = new DashboardHistoryResponse(snapshot, "ORG", through, from, through, current.QueryId,
                current.Outcome, current.Truncated,
                current.Rows.Select(row => DashboardMetricPoint.FromMetric(row.Metric)).ToArray(), null, null)
            {
                Chart = comparison,
                ChartPresentation = DashboardHistoryChart.Present(comparison, "sum_daily_counts", references),
                ChartComparisonEvidence = new(new(from, through, current.QueryId),
                    new(previousSelection.PeriodStart, previousSelection.PeriodEnd, previous.QueryId,
                        previous.Rows.Select(row => DashboardMetricPoint.FromMetric(row.Metric)).ToArray()))
            };
            check(OpenApiWireChecks.Matches("DashboardHistoryResponse", response),
                "Grouped Orders and their evidence conform to the published web contract.");
        }
    }

    private static void CheckDashboardHistorySnapshotPins(Action<bool, string> check)
    {
        var historicalCutoff = new DateOnly(2026, 11, 30);
        check(ProductDashboardEndpoints.HasHistoryChartSnapshotPins(null, null, null, null) &&
            ProductDashboardEndpoints.HasHistoryChartSnapshotPins(false, null, historicalCutoff, null),
            "History without a chart keeps its existing snapshot requirements.");
        check(!ProductDashboardEndpoints.HasHistoryChartSnapshotPins(true, null, null, null) &&
            !ProductDashboardEndpoints.HasHistoryChartSnapshotPins(true, " ", null, null) &&
            ProductDashboardEndpoints.HasHistoryChartSnapshotPins(true, "current-snapshot", null, null),
            "A current chart request requires a current snapshot ID.");
        check(!ProductDashboardEndpoints.HasHistoryChartSnapshotPins(true, "current-snapshot", historicalCutoff, null) &&
            !ProductDashboardEndpoints.HasHistoryChartSnapshotPins(true, "current-snapshot", historicalCutoff, " ") &&
            !ProductDashboardEndpoints.HasHistoryChartSnapshotPins(true, null, historicalCutoff, "historical-snapshot") &&
            ProductDashboardEndpoints.HasHistoryChartSnapshotPins(true, "current-snapshot", historicalCutoff,
                "historical-snapshot"),
            "A historical chart request requires both current and historical snapshot IDs.");
    }

    private static void CheckDashboardHistory(Action<bool, string> check)
    {
        const string measure = "K_ORG_NET_REV";
        const decimal exact = 9007199254740993.125m;
        var from = new DateOnly(2026, 11, 24);
        var through = from.AddDays(6);
        var snapshot = new EvidenceSnapshot("snapshot-revenue", "organization-v1", "access-policy-v1");
        var selection = new RegisteredMetricSelection("ORG", [measure], from, through, null, null, 7);
        var access = new DashboardAccessContext(ManagementRole.SeniorManager, ManagedScopeType.Organization,
            "ORG", snapshot, []);
        var rows = Enumerable.Range(0, 7).Select(day => new VerifiedMetricEvidence(new AuthorizedReportMetric(
            $"point-{day}", "ORG", measure, from.AddDays(day), null, null, exact + day, $"source-{day}",
            "definition-v1", "million_toman", 3, "Revenue"), [])).Reverse().ToArray();
        var read = new RegisteredMetricRead(Guid.NewGuid(), "available", rows, false);
        var policy = new ChartPolicy();
        var built = DashboardHistoryChart.Build(access, through, selection, read, policy);
        var chart = built.Chart ?? throw new InvalidDataException("Complete verified revenue history must produce a chart.");
        check(chart is { SourceKind: "dashboard", SourceId: "history/K_ORG_NET_REV", ScopeRef: "ORG",
                SnapshotId: "snapshot-revenue", Type: "line", MeasureRef: measure, Unit: "million_toman",
                Axis.DisplayPrecision: 3, Categories.Length: 7, Series.Length: 1 } &&
            chart.Categories.Select(category => category.Id).SequenceEqual(rows.Reverse().Select(row =>
                row.Metric.Period.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
            "Dashboard history chart pins the approved scalar measure, unit and seven ordered dates.");
        check(chart.Series[0].Points.Zip(rows.Reverse(), (point, row) => point.Value == row.Metric.Value &&
                point.Lineage.QueryId == row.Metric.QueryId && point.Lineage.EvidenceRef == row.Metric.Id &&
                point.Lineage.ScopeRef == row.Metric.ScopeId && point.Lineage.SnapshotId == snapshot.Id &&
                point.Lineage.SourceVersion == chart.SourceVersion && point.Lineage.MeasureRef == row.Metric.KpiId)
            .All(matches => matches), "Each dashboard chart point preserves the exact authorized value and source references.");
        var repeat = DashboardHistoryChart.Build(access, through, selection,
            read with { QueryId = Guid.NewGuid(), Rows = rows.Reverse().ToArray() }, policy).Chart!;
        check(ChartSpecSerializer.Serialize(chart).SequenceEqual(ChartSpecSerializer.Serialize(repeat)),
            "The same pinned history produces identical chart bytes when the receipt or row order changes.");
        var webOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var historyPoints = rows.Select(row => row.Metric).Select(metric => new DashboardMetricPoint(metric.Id,
            metric.ScopeId, metric.KpiId, metric.Period, metric.DimensionType, metric.DimensionValue,
            metric.Value.ToString(CultureInfo.InvariantCulture), metric.QueryId, metric.DefinitionId,
            metric.Unit, metric.Precision, metric.Label)).ToArray();
        var history = new DashboardHistoryResponse(snapshot, "ORG", through, from, through, read.QueryId,
            read.Outcome, read.Truncated, historyPoints, null, null);
        var baseline = JsonSerializer.SerializeToElement(history, webOptions);
        var rendered = JsonSerializer.SerializeToElement(history with { Chart = chart }, webOptions);
        var unavailable = JsonSerializer.SerializeToElement(history with { ChartUnavailableCode = "data_unavailable" }, webOptions);
        check(!baseline.TryGetProperty("chart", out _) && !baseline.TryGetProperty("chartUnavailableCode", out _) &&
            !rendered.TryGetProperty("chartUnavailableCode", out _) && !unavailable.TryGetProperty("chart", out _) &&
            unavailable.GetProperty("chartUnavailableCode").GetString() == "data_unavailable" &&
            rendered.GetProperty("chart").GetProperty("series")[0].GetProperty("points")[0]
                .GetProperty("value").GetString() == "9007199254740993.125",
            "History omits absent chart fields and serializes exact chart decimals as strings.");
        if (OpenApiWireChecks.Enabled)
        {
            check(OpenApiWireChecks.Matches("DashboardHistoryResponse", history) &&
                OpenApiWireChecks.Matches("DashboardHistoryResponse", history with { Chart = chart }) &&
                OpenApiWireChecks.Matches("DashboardHistoryResponse", history with { ChartUnavailableCode = "data_unavailable" }),
                "Baseline, available, and unavailable history responses conform to web-v1.");
        }
        check(DashboardHistoryChart.Build(access, through, selection, read with { Rows = rows[1..] }, policy)
                is { Chart: null, Code: "data_unavailable" },
            "A missing daily observation does not produce a fabricated chart point.");
        check(DashboardHistoryChart.Build(access, through, selection,
                read with { Rows = [rows[1], .. rows[1..]] }, policy) is { Chart: null, Code: "invalid_lineage" } &&
            DashboardHistoryChart.Build(access, through, selection,
                read with { Rows = [rows[0] with { Metric = rows[0].Metric with { ScopeId = "U1" } }, .. rows[1..]] }, policy)
                is { Chart: null, Code: "invalid_lineage" } &&
            DashboardHistoryChart.Build(access, through, selection,
                read with { Rows = [rows[0] with { Metric = rows[0].Metric with { DefinitionId = "definition-v2" } }, .. rows[1..]] }, policy)
                is { Chart: null, Code: "incompatible_shape" },
            "Duplicate dates, inconsistent scope, and mixed definitions close chart delivery.");
        check(DashboardHistoryChart.Build(access with { Role = ManagementRole.UnitManager }, through, selection, read, policy)
                is { Chart: null, Code: "incompatible_shape" } &&
            DashboardHistoryChart.Build(access, through.AddDays(1), selection, read, policy)
                is { Chart: null, Code: "incompatible_shape" } &&
            DashboardHistoryChart.Build(access, through, selection with { BeforePeriod = through }, read, policy)
                is { Chart: null, Code: "incompatible_shape" } &&
            DashboardHistoryChart.Build(access, through, selection with { DimensionType = "city" }, read, policy)
                is { Chart: null, Code: "incompatible_shape" } &&
            DashboardHistoryChart.Build(access, through, selection, read, policy with { MaxPointsPerChart = 6 })
                is { Chart: null, Code: "chart_limit" },
            "Chart delivery requires the Senior scope, exact cutoff, scalar request, no cursor, and effective limits.");
    }
}
