using System.Collections.Immutable;
using System.Text.Json.Serialization;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record AdditionalKpiItem(NativeCatalogEntry Definition, SharedVisualizationSetting Visualization,
    string Outcome, Guid QueryId, DashboardMetricPoint[] Points, ChartSpec[] Charts, string? ChartUnavailableCode)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DashboardChartPresentation? ChartPresentation { get; init; }
}
internal sealed record AdditionalKpiPage(EvidenceSnapshot Snapshot, string ScopeId, DateOnly From, DateOnly Through,
    AdditionalKpiItem[] Items, string? NextCursor);

// Additional metrics are discovered from exact snapshot pins, not a static KPI list
// or the current Management Center catalog. Every value still comes from the
// independently verified registered metric history service.
internal sealed class ProductAdditionalKpiService(AccessPolicy policy, INativeKpiEvidencePort query,
    ReportEvidenceService reports, ISharedVisualizationReader settings, ChartPolicy chartPolicy, AuditService audit)
{
    internal async Task<AdditionalKpiPage?> ReadAsync(DecisionActor actor, EvidenceProjection projection, string scopeId,
        DateOnly from, DateOnly through, string? after, int? limit, bool useCurrentPresentation, CancellationToken token)
    {
        var principal = new AuthenticatedManager(actor.Id);
        var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, scopeId);
        var current = new EvidenceProjection(projection.Snapshot with {OrganizationVersion = actor.OrganizationVersion}, actor.Organization);
        if (policy.DescribeDashboardAccess(principal, current) is not { } currentAccess ||
            policy.DescribeDashboardAccess(principal, projection) is not { } historicalAccess ||
            currentAccess.ScopeId != actor.ScopeId || historicalAccess.ScopeId != currentAccess.ScopeId ||
            historicalAccess.Role != currentAccess.Role || policy.Authorize(principal, current, request) is null ||
            policy.Authorize(principal, projection, request) is not { } grant)
        {
            return null;
        }
        var max = Math.Min(10, chartPolicy.MaxCharts);
        var size = limit ?? Math.Min(5, max);
        if (size<1 || size>max || from>through || through.DayNumber-from.DayNumber>30 ||
            (after is not null && (!NativeKpiSql.ValidId(after) || !after.StartsWith("P_", StringComparison.Ordinal))) ||
            await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff || through>cutoff)
        {
            throw new ArgumentException("Invalid additional KPI page or date window.");
        }
        var definitions = await query.ReadNativeCatalogAsync(grant, after, size+1, token);
        var result = new List<AdditionalKpiItem>();
        var acceptedCharts = ImmutableArray<ChartSpec>.Empty;
        foreach (var definition in definitions.Take(size))
        {
            var display = await settings.ReadAsync(definition.KpiId, definition.DefinitionId, projection.Snapshot.PolicyVersion,
                actor.BusinessDay ?? 0, useCurrentPresentation && actor.BusinessDay is >0, token);
            var selection = new RegisteredMetricSelection(scopeId, [definition.KpiId], from, through, null, null,
                RegisteredMetricSelection.DashboardMaximumRecords){DashboardRead = true};
            var read = await reports.ReadRegisteredMetricsForActorAsync(principal, projection.Snapshot, selection, null, token);
            if (read.Outcome == "refused_out_of_scope")
            {
                return null;
            }
            var metrics = read.Rows.Select(r => r.Metric).OrderBy(r => r.Period).ToArray();
            if (metrics.Any(m => m.DefinitionId != definition.DefinitionId || m.KpiId != definition.KpiId ||
                m.ScopeId != scopeId || m.Unit != definition.Unit || m.Precision != definition.Precision ||
                m.DimensionType is not null || m.DimensionValue is not null || m.Period<from || m.Period>through) ||
                metrics.Select(m => m.Period).Distinct().Count() != metrics.Length)
            {
                throw new InvalidDataException("Additional KPI history differs from its exact definition and scope.");
            }
            var points = metrics.Select(DashboardMetricPoint.FromMetric).ToArray();
            var complete = metrics.Length == through.DayNumber-from.DayNumber+1 && !read.Truncated;
            var outcome = metrics.Length == 0?"data_unavailable":complete?"available":"incomplete";
            ChartSpec[] charts = [];
            DashboardChartPresentation? chartPresentation = null;
            string? unavailable = metrics.Length == 0?"data_unavailable":"incomplete";
            // Do not connect missing days or invent null evidence. Complete verified
            // scalar series can be a trend or explicit comparison of daily categories.
            if (complete)
            {
                var built = DashboardHistoryChart.BuildAdditional(projection.Snapshot, selection, read, chartPolicy,
                    definition, display.ChartType, display.Version);
                unavailable = built.Code;
                if (built.Chart is { } chart)
                {
                    var proposed = acceptedCharts.Add(chart);
                    if (ChartSpecSerializer.SerializeChartSection(proposed, []).Length <= chartPolicy.MaxChartResponseBytes)
                    {
                        charts = [chart];
                        acceptedCharts = proposed;
                        unavailable = null;
                        chartPresentation = DashboardHistoryChart.Present(chart, null,
                            DashboardHistoryChart.ReadAdditionalReferences(projection.Snapshot, cutoff, metrics[^1], definition));
                    }
                    else
                    {
                        unavailable = "chart_limit";
                    }
                }
            }
            result.Add(new(definition, display, outcome, read.QueryId, points, charts, unavailable)
            {
                ChartPresentation = chartPresentation
            });
        }
        var response = new AdditionalKpiPage(projection.Snapshot, scopeId, from, through, result.ToArray(),
            definitions.Count>size?definitions[size-1].KpiId:null);
        await audit.RecordAsync(new(AuditEventKind.EvidenceDelivery, actor.Id, projection.Snapshot.Id,
            projection.Snapshot.OrganizationVersion, projection.Snapshot.PolicyVersion, "additional-kpis",
            "monitor-performance", scopeId, "authorized", AuditService.HashOf(response), null, null, null,
            AuditService.CurrentTraceId(), null), token);
        return response;
    }
}
