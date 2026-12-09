using System.Collections.Immutable;
using System.Globalization;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.ChartPresentation.Building;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.BackgroundWorker.Modules.Reporting;

public sealed record ReportChartSet(string ReportId, string VersionRef, string ManagerId, string ScopeId,
    string SnapshotId, string EvidenceId, ChartPolicy Policy, ImmutableArray<ChartSpec> Charts,
    ImmutableArray<ChartUnavailable> UnavailableCharts);

/// <summary>Selects report charts from immutable, already verified KPI runs without changing report content.</summary>
public static class ReportChartPolicy
{
    public static ReportChartSet Build(InternalReport report, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, ChartPolicy policy)
    {
        policy.Validate();
        var candidate = report.Candidate;
        var evidence = report.Evidence;
        var version = "report-version/" + candidate.Id; // Both existing publication functions use this identity.
        var charts = ImmutableArray.CreateBuilder<ChartSpec>();
        var unavailable = ImmutableArray.CreateBuilder<ChartUnavailable>();
        var scope = candidate.Scope;
        ReportChartSet Result() => new(candidate.Id, version, scope.ManagerId, scope.EntityId,
            evidence.SnapshotId, evidence.Id, policy, charts.ToImmutable(), unavailable.ToImmutable());
        if (candidate.EvidenceId != evidence.Id || candidate.Scope != evidence.Scope)
        {
            return Result();
        }

        var source = new ChartSource("report", candidate.Id, version, scope.EntityId, evidence.SnapshotId);
        var priorities = evidence.RecipientContext?.PriorityKpiIds ?? [];
        var rank = priorities.Select((id, index) => (id, index)).GroupBy(x => x.id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().index, StringComparer.Ordinal);
        // Initial policy deliberately charts only KPIs whose registered definition belongs to this scope.
        // Authorized descendant and cross-measure comparisons need their own explicit evidence shape.
        var selected = candidate.Numbers.GroupBy(n => n.KpiId, StringComparer.Ordinal)
            .Where(g => definitions.TryGetValue(g.Key, out var definition) && definition.EntityId == scope.EntityId)
            .OrderBy(g => rank.GetValueOrDefault(g.Key, int.MaxValue)).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(policy.MaxCharts);

        foreach (var group in selected)
        {
            var id = "kpi/" + group.Key;
            var definition = definitions[group.Key];
            var matching = runs.Where(r => r.KpiId == group.Key && r.DefinitionId == definition.Id &&
                r.SnapshotId == evidence.SnapshotId && r.Unit == definition.Unit && r.Precision == definition.Precision &&
                evidence.QueryIds.Contains(r.QueryId, StringComparer.Ordinal) &&
                group.All(n => n.QueryId == r.QueryId && n.DefinitionId == definition.Id)).ToArray();
            var result = matching.Length == 1 && matching[0].ResultHash == IntakeFingerprint.Of(matching[0].Points)
                ? BuildChart(id, candidate.DataThrough, source, evidence.Id, definition, matching[0], policy)
                : new ChartBuildResult("unavailable", null, "invalid_lineage");
            if (result.Chart is { } chart)
            {
                var proposed = charts.ToImmutable().Add(chart);
                if (ChartSpecSerializer.SerializeChartSection(proposed, unavailable.ToImmutable()).Length <= policy.MaxChartResponseBytes)
                {
                    charts.Add(chart);
                    continue;
                }
                result = new("unavailable", null, "chart_limit");
            }
            unavailable.Add(new(id, result.Code ?? "data_unavailable", "نمودار در دسترس نیست."));
        }

        // If the entire chart section cannot fit, preserve canonical content; report no chart data.
        if (ChartSpecSerializer.SerializeChartSection(charts.ToImmutable(), unavailable.ToImmutable()).Length >
            policy.MaxChartResponseBytes)
        {
            charts.Clear();
            unavailable.Clear();
            unavailable.Add(new("report-charts", "chart_limit", "نمودارهای گزارش در دسترس نیستند."));
        }
        return Result();
    }

    private static ChartBuildResult BuildChart(string id, DateOnly cutoff, ChartSource source, string evidenceId,
        KpiDefinition definition, KpiRun run, ChartPolicy policy)
    {
        var scalar = string.IsNullOrWhiteSpace(definition.Dimension);
        var from = scalar ? DateOnly.FromDayNumber(Math.Max(DateOnly.MinValue.DayNumber,
            cutoff.DayNumber - policy.ReportTrendDays + 1)) : cutoff;
        var rows = run.Points.Where(p => p.Date >= from && p.Date <= cutoff).ToArray();
        if (rows.Length == 0 || scalar && rows.Length < 2 || !scalar && rows.Length < 2)
        {
            return new("unavailable", null, "data_unavailable");
        }
        if (rows.Any(p => scalar ? p.Dimension is not null : string.IsNullOrWhiteSpace(p.Dimension)) ||
            rows.Any(p => p.Status != "available" && p.Value is not null))
        {
            return new("unavailable", null, "incompatible_shape");
        }

        string Category(KpiPoint p) => scalar ? p.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : p.Dimension!;
        var ordered = rows.OrderBy(Category, StringComparer.Ordinal).ToArray();
        var lineage = new ChartLineage(run.QueryId, evidenceId, source.ScopeRef, source.SnapshotId,
            source.Version, definition.KpiId);
        var categories = ordered.Select((p, i) => new ChartCategory(Category(p), Category(p), i)).ToImmutableArray();
        var points = ordered.Select(p => new ChartPointInput(Category(p), p.Value, lineage)).ToImmutableArray();
        var grouping = scalar ? "date" : definition.Dimension;
        var type = scalar ? "line" : "bar";
        var intent = new ChartIntent(type, definition.KpiId, from, cutoff, grouping);
        var approved = new ChartEvidence(id, source, definition.KpiId, definition.Name,
            new ChartAxis(definition.Unit, definition.Precision),
            scalar ? ChartResultShape.TimeSeries : ChartResultShape.CategoryComparison, categories,
            [new ChartSeriesInput(definition.KpiId, definition.Name, 0, definition.Unit, points)],
            From: from, Through: cutoff, Grouping: grouping);
        return ChartSpecBuilder.Build(intent, approved, policy);
    }
}
