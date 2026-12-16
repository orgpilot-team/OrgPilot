using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record DashboardHierarchyResponse(EvidenceSnapshot Snapshot, string ScopeId, DashboardHierarchyView Hierarchy);
internal sealed record DashboardMetricPoint(string Id, string ScopeId, string Measure, DateOnly Period,
    string? DimensionType, string? DimensionValue, string Value, string SourceQueryId, string DefinitionId,
    string Unit, int? Precision, string Label)
{
    internal static DashboardMetricPoint FromMetric(AuthorizedReportMetric metric) =>
        new(metric.Id, metric.ScopeId, metric.KpiId, metric.Period, metric.DimensionType, metric.DimensionValue,
            metric.Value.ToString(CultureInfo.InvariantCulture), metric.QueryId, metric.DefinitionId,
            metric.Unit, metric.Precision, metric.Label);
}
internal sealed record DashboardHistoryResponse(EvidenceSnapshot Snapshot, string ScopeId, DateOnly Cutoff,
    DateOnly From, DateOnly Through, Guid QueryId, string Outcome, bool Truncated,
    IReadOnlyList<DashboardMetricPoint> Points, DateOnly? NextBeforePeriod, string? NextAfterDimensionValue)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChartSpec? Chart { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChartUnavailableCode { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DashboardChartComparisonEvidence? ChartComparisonEvidence { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DashboardChartPresentation? ChartPresentation { get; init; }
}
internal sealed record DashboardDateEntry(DateOnly DataThrough, EvidenceSnapshot Snapshot,
    string VersionKind, string? RestatementReason);
internal sealed record DashboardDatesResponse(EvidenceSnapshot Snapshot, string ScopeId, DateOnly From,
    DateOnly Through, IReadOnlyList<DashboardDateEntry> Dates);
internal sealed record WorkflowStageView(string WorkflowId, int Stage, DateOnly Period, int? WithinSla,
    int? SlaPopulation, string? MedianHours, int? Backlog, bool Bottleneck);
internal sealed record WorkflowStateResponse(EvidenceSnapshot Snapshot, string ScopeId, DateOnly Cutoff,
    Guid QueryId, string Outcome, IReadOnlyList<WorkflowStageView> Stages,
    JsonElement? ControlRoom = null);

internal sealed class ProductDashboardService(AccessPolicy policy, IDashboardEvidencePort query,
    ReportEvidenceService reports, ScopedEvidenceService evidence, IProtectedFileArchive archive, ChartPolicy chartPolicy)
{
    internal DashboardHierarchyResponse? ReadHierarchy(DecisionActor actor, EvidenceProjection projection)
    {
        if (Access(actor, projection) is not { OrganizationHierarchy: { } hierarchy } access)
        {
            return null;
        }
        return new(projection.Snapshot, access.ScopeId, hierarchy);
    }

    internal async Task<object?> ReadHomeReviewAsync(DecisionActor actor, EvidenceProjection projection, CancellationToken token)
    {
        var manager = new AuthenticatedManager(actor.Id);
        var grants = policy.AuthorizeHomeHealth(manager, CurrentAuthority(actor, projection), projection, actor.ScopeId);
        if (grants.Count == 0 || Access(actor, projection) is not { } access ||
            await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff) return null;
        var (units, teams) = await query.ReadHomeHealthLabelSourcesAsync(grants[0].Grant, token);
        var ids = grants.Select(item => item.Node.Id).ToHashSet(StringComparer.Ordinal);
        var labels = await OrganizationSourceFiles.ReadLabelsAsync(archive, units, teams, ids, token, allowMissingFiles: true);
        // Unchanged open items stay outside the ranked feed and its counters.
        HomeSignalsResponse? retained = null;
        HomeSignalMember[] active = [];
        if (policy.AuthorizeReport(manager, projection, access.ScopeId) is { } report)
        {
            var scopes = access.VisibleScopes.Select(scope => scope.Id).ToHashSet(StringComparer.Ordinal);
            var source = await query.ReadHomeSignalSourceAsync(report, token);
            active = HomeSignalProjection.Project(projection.Snapshot, access.ScopeId, actor.Id, scopes, cutoff, source, 4096)
                .Items.SelectMany(item => item.Members).Where(member => !member.Suppressed).ToArray();
            retained = HomeSignalProjection.Project(projection.Snapshot, access.ScopeId, actor.Id, scopes, cutoff,
                source, 50, retainedOnly: true);
        }
        // The day-eight rule follows the Persian month. The longest review window is thirteen days.
        var calendar = new PersianCalendar();
        var eligibleDates = Enumerable.Range(0, 13).Select(offset => cutoff.AddDays(-offset))
            .Where(date => calendar.GetDayOfMonth(date.ToDateTime(TimeOnly.MinValue)) >= 8).ToArray();
        var nodes = new List<object>();
        foreach (var (node, summaryGrant) in grants)
        {
            var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, node.Id);
            var detailed = CurrentlyAuthorized(actor, projection, request) ? policy.Authorize(manager, projection, request) : null;
            var review = await query.ReadHomeReviewAsync(detailed ?? summaryGrant, eligibleDates, token);
            var alerts = active.Where(member => member.ScopeId == node.Id)
                .Select(member => new { member.EpisodeId, member.Title, member.Severity }).ToArray();
            var classification = review.GetProperty("critical").GetInt32() > 0 || alerts.Any(x => x.Severity == "critical")
                ? "critical" : review.GetProperty("warning").GetInt32() > 0 || alerts.Length > 0 ? "warning"
                : review.GetProperty("healthy").GetInt32() > 0 ? "healthy" : "unavailable";
            nodes.Add(new { node.Id, node.ParentId, displayName = labels.GetValueOrDefault(node.Id), review, alerts, classification });
        }
        return new { projection.Snapshot, actor.ScopeId, cutoff, nodes, retained, recipientId = actor.Id };
    }

    internal async Task<HomeHealthResponse?> ReadHomeHealthAsync(DecisionActor actor, EvidenceProjection projection,
        CancellationToken token)
    {
        var grants = policy.AuthorizeHomeHealth(new(actor.Id), CurrentAuthority(actor, projection), projection,
            actor.ScopeId);
        if (grants.Count == 0)
        {
            return null;
        }

        var cutoff = await query.ReadCutoffAsync(projection.Snapshot.Id, token);
        var (units, teams) = await query.ReadHomeHealthLabelSourcesAsync(grants[0].Grant, token);
        var ids = grants.Select(item => item.Node.Id).ToHashSet(StringComparer.Ordinal);
        var labels = await OrganizationSourceFiles.ReadLabelsAsync(archive, units, teams, ids, token,
            allowMissingFiles: true);
        var nodes = new List<HomeHealthNode>(grants.Count);
        foreach (var (node, grant) in grants)
        {
            var health = cutoff is null ? HomeHealthEvidence.Unavailable :
                HomeHealthEvidence.FromCounts(await query.ReadHomeHealthCountsAsync(grant, token));
            nodes.Add(new(node.Id, node.ParentId, labels.GetValueOrDefault(node.Id), health));
        }
        return new(projection.Snapshot, actor.ScopeId, cutoff, nodes);
    }

    internal async Task<HomeSignalsResponse?> ReadHomeSignalsAsync(DecisionActor actor, EvidenceProjection projection,
        int limit, CancellationToken token)
    {
        var manager = new AuthenticatedManager(actor.Id);
        if (Access(actor, projection) is not { } access ||
            policy.AuthorizeReport(manager, projection, access.ScopeId) is not { } grant)
        {
            return null;
        }
        var scopes = access.VisibleScopes.Select(scope => scope.Id).ToHashSet(StringComparer.Ordinal);
        var cutoff = await query.ReadCutoffAsync(projection.Snapshot.Id, token);
        var source = await query.ReadHomeSignalSourceAsync(grant, token);
        return HomeSignalProjection.Project(projection.Snapshot, access.ScopeId, actor.Id, scopes, cutoff, source, limit);
    }

    internal async Task<DashboardCatalogResponse?> ReadCatalogAsync(DecisionActor actor, EvidenceProjection projection,
        string scopeId, CancellationToken token)
    {
        var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, scopeId);
        if (Access(actor, projection) is null || !CurrentlyAuthorized(actor, projection, request) ||
            policy.Authorize(new(actor.Id), projection, request) is not { } grant ||
            await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff)
            return null;
        var items = await ReadCatalogEntriesAsync(grant, token);
        return new(projection.Snapshot, scopeId, cutoff, items);
    }

    private async Task<IReadOnlyList<DashboardCatalogEntry>> ReadCatalogEntriesAsync(EvidenceGrant grant,
        CancellationToken token)
    {
        var items = await query.ReadDashboardCatalogAsync(grant, token);
        if (items.Count > 256 || items.Select(item => item.KpiId).Distinct(StringComparer.Ordinal).Count() != items.Count)
        {
            throw new InvalidDataException("Dashboard catalog exceeds its bound or is ambiguous.");
        }
        return items;
    }

    // Group retrieval by scope rather than one HTTP request per KPI. Paging
    // limits payload size; every history and comparison retains its own evidence receipt.
    internal async Task<DashboardScopeResponse?> ReadScopeAsync(DecisionActor actor, EvidenceProjection projection,
        string scopeId, string? after, CancellationToken token)
    {
        const int pageSize = 8;
        if (await ReadCatalogAsync(actor, projection, scopeId, token) is not { } catalog) return null;
        if (after is not null && !catalog.Items.Any(item => item.KpiId == after))
            throw new ArgumentException("Invalid scope catalog cursor.");
        var selected = catalog.Items.Where(item => after is null ||
            StringComparer.Ordinal.Compare(item.KpiId, after) > 0).Take(pageSize + 1).ToArray();
        var result = new List<DashboardScopeMetric>();
        foreach (var item in selected.Take(pageSize))
        {
            var cutoff = catalog.Cutoff;
            var bound = cutoff.AddDays(-Math.Min(365, cutoff.DayNumber));
            var from = item.HistoryStart is { } start && start >= bound ? start : item.HistoryStart is null ? cutoff : bound;
            var history = new List<DashboardHistoryResponse>();
            var comparisons = new List<DashboardPeriodComparison>();
            if (item.HistoryStart is not null)
            {
                var selection = new RegisteredMetricSelection(scopeId, [item.KpiId], from, cutoff, null, null, 31)
                    { DashboardRead = true };
                for (var page = 0; ; page++)
                {
                    if (page >= 12) throw new InvalidDataException("Scope history exceeds its bounded scalar range.");
                    if (await ReadHistoryAsync(actor, projection, selection, token) is not { } read) return null;
                    history.Add(read);
                    if (!read.Truncated) break;
                    if (read.NextBeforePeriod is not { } cursor || selection.BeforePeriod is { } before && cursor >= before)
                        throw new InvalidDataException("Scope history cursor did not advance.");
                    selection = selection with { BeforePeriod = cursor };
                }
                var periods = history.SelectMany(page => page.Points).Select(point => point.Period).ToHashSet();
                foreach (var days in new[] { 7, 14, 30 })
                {
                    if (cutoff.DayNumber < days * 2 - 1 ||
                        Enumerable.Range(0, days * 2).Any(offset => !periods.Contains(cutoff.AddDays(-offset)))) continue;
                    var comparison = new RegisteredMetricSelection(scopeId, [item.KpiId], cutoff.AddDays(1-days),
                        cutoff, null, null, 31);
                    if (await ReadComparisonAsync(actor, projection, comparison, token) is not { } compared) return null;
                    comparisons.Add(compared);
                }
            }
            result.Add(new(item, from, history, comparisons));
        }
        return new(catalog.Snapshot, scopeId, catalog.Cutoff, result,
            selected.Length > pageSize ? selected[pageSize - 1].KpiId : null);
    }

    internal async Task<DashboardWorkloadResponse?> ReadWorkloadAsync(DecisionActor actor,
        EvidenceProjection projection, string scopeId, CancellationToken token)
    {
        var request = new EvidenceRequest(EvidenceResource.Workload, EvidencePurpose.ManageWorkload, scopeId);
        if (Access(actor, projection) is not { Role: ManagementRole.TeamSupervisor } ||
            actor.ScopeId != scopeId || !CurrentlyAuthorized(actor, projection, request) ||
            await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff)
            return null;
        var read = await evidence.ReadForActorAsync(new(actor.Id), projection.Snapshot, request, token);
        if (read.Outcome == "refused_out_of_scope") return null;
        var rows = read.Rows.Select(row => new DashboardWorkloadRow(row.GetProperty("member_id").GetString()!,
            row.GetProperty("open_tasks").GetInt32())).OrderBy(row => row.MemberId, StringComparer.Ordinal).ToArray();
        if (rows.Any(row => string.IsNullOrWhiteSpace(row.MemberId) || row.OpenTasks < 0) ||
            rows.Select(row => row.MemberId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new InvalidDataException("Invalid workload projection.");
        return new(projection.Snapshot, scopeId, cutoff, read.Outcome, rows);
    }

    internal async Task<DashboardDatesResponse?> ReadDatesAsync(DecisionActor actor, EvidenceProjection current,
        DateOnly from, DateOnly through, CancellationToken token)
    {
        if (current.Snapshot.OrganizationVersion != actor.OrganizationVersion ||
            Access(actor, current) is not { } access ||
            await query.ReadCutoffAsync(current.Snapshot.Id, token) is not { } cutoff)
        {
            return null;
        }
        if (from > through || through > cutoff || through.DayNumber - from.DayNumber > 30)
        {
            throw new ArgumentException("Invalid dashboard date window.");
        }

        var dates = new List<DashboardDateEntry>();
        foreach (var row in await query.ReadDashboardDatesAsync(from, through, token))
        {
            if (await query.ReadProjectionAsync(row.SnapshotId, token) is not { } pinned ||
                Access(actor, pinned) is null)
            {
                continue;
            }
            dates.Add(new(row.Date, pinned.Snapshot, row.CorrectionReason is null ? "as_reported" : "restated",
                row.CorrectionReason));
        }
        return new(current.Snapshot, access.ScopeId, from, through, dates);
    }

    internal async Task<DashboardHistoryResponse?> ReadHistoryAsync(DecisionActor actor, EvidenceProjection projection,
        RegisteredMetricSelection selection, CancellationToken token, bool includeChart = false, bool chartComparison = false)
    {
        if (Access(actor, projection) is not { } access || !CurrentlyAuthorized(actor, projection,
                new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, selection.ScopeId)))
        {
            return null;
        }
        selection = selection with { DashboardRead = true };
        if (!selection.IsValid())
        {
            throw new ArgumentException("Invalid registered metric history selection.");
        }
        var manager = new AuthenticatedManager(actor.Id);
        var measure = selection.Measures[0];
        var measureRequest = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance,
            selection.ScopeId, measure);
        if (includeChart && !CurrentlyAuthorized(actor, projection, measureRequest))
        {
            return null;
        }
        if (await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff)
        {
            return null;
        }
        if (selection.PeriodEnd > cutoff)
        {
            throw new ArgumentException("A history selection cannot extend beyond its pinned cutoff.");
        }
        var result = await reports.ReadRegisteredMetricsForActorAsync(manager, projection.Snapshot,
            selection, null, token);
        if (result.Outcome == "refused_out_of_scope")
        {
            return null;
        }
        var points = result.Rows.Select(row => DashboardMetricPoint.FromMetric(row.Metric)).ToArray();
        var cursor = result.Truncated && points.Length > 0 ? points[^1] : null;
        var response = new DashboardHistoryResponse(projection.Snapshot, selection.ScopeId, cutoff,
            selection.PeriodStart, selection.PeriodEnd, result.QueryId, result.Outcome, result.Truncated,
            points, cursor?.Period, cursor?.DimensionValue);
        if (!includeChart)
        {
            return response;
        }
        var days = selection.PeriodEnd.DayNumber - selection.PeriodStart.DayNumber + 1;
        if (!DashboardHistoryChart.SupportsHistory(access, cutoff, selection) ||
            chartComparison && selection.PeriodStart.DayNumber < days)
        {
            return response with { ChartUnavailableCode = "incompatible_shape" };
        }
        var catalogRequest = measureRequest with { Measure = null };
        if (policy.Authorize(manager, projection, catalogRequest) is not { } catalogGrant ||
            policy.Authorize(manager, projection, measureRequest) is not { } measureGrant)
        {
            return null;
        }
        var catalog = (await ReadCatalogEntriesAsync(catalogGrant, token)).SingleOrDefault(item => item.KpiId == measure);
        if (catalog is null)
        {
            return response with { ChartUnavailableCode = "incompatible_shape" };
        }
        RegisteredMetricSelection? priorSelection = null;
        RegisteredMetricRead? prior = null;
        if (chartComparison)
        {
            priorSelection = DashboardPeriodComparison.PreviousWindow(selection);
            prior = await reports.ReadRegisteredMetricsForActorAsync(manager, projection.Snapshot,
                priorSelection, null, token);
            if (prior.Outcome == "refused_out_of_scope")
            {
                return null;
            }
        }
        var queryIds = result.Rows.Concat(prior?.Rows ?? []).Select(row => row.Metric.QueryId)
            .Distinct(StringComparer.Ordinal).ToArray();
        var method = queryIds.Length == 0 ? null : await query.ReadPeriodAggregationAsync(measureGrant, queryIds, token);
        var built = DashboardHistoryChart.Build(access, cutoff, selection, result, chartPolicy, catalog, method,
            priorSelection, prior);
        if (built.Chart is not { } chart)
        {
            return response with { ChartUnavailableCode = built.Code };
        }
        var anchor = result.Rows.Single(row => row.Metric.Period == cutoff).Metric;
        return response with
        {
            Chart = chart,
            ChartPresentation = DashboardHistoryChart.Present(chart, method,
                DashboardHistoryChart.ReadReferences(projection.Snapshot, cutoff, anchor, catalog)),
            ChartComparisonEvidence = priorSelection is null || prior is null ? null : new(
                new(selection.PeriodStart, selection.PeriodEnd, result.QueryId),
                new(priorSelection.PeriodStart, priorSelection.PeriodEnd, prior.QueryId,
                    prior.Rows.Select(row => DashboardMetricPoint.FromMetric(row.Metric)).ToArray()))
        };
    }

    internal async Task<DashboardPeriodComparison?> ReadComparisonAsync(DecisionActor actor,
        EvidenceProjection projection, RegisteredMetricSelection selection, CancellationToken token)
    {
        if (Access(actor, projection) is null || !CurrentlyAuthorized(actor, projection,
                new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, selection.ScopeId)))
        {
            return null;
        }
        selection = selection with { DashboardRead = true };
        if (!selection.IsValid() || selection.Measures.Count != 1 || selection.BeforePeriod is not null ||
            (selection.DimensionType is not null && selection.DimensionValue is null))
        {
            throw new ArgumentException("A comparison requires a single registered measure and exact dimension.");
        }
        var days = selection.PeriodEnd.DayNumber - selection.PeriodStart.DayNumber + 1;
        var monthToDate = selection.Measures[0] is "K_ORG_REV_MTD_ATTAIN" or "K_ENT_CONTRACT_MTD";
        if (days > (monthToDate ? RegisteredMetricSelection.DashboardMaximumRecords : 30) ||
            selection.PeriodStart.DayNumber < days)
        {
            throw new ArgumentException("A comparison exceeds the bounded history window.");
        }
        if (await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff)
        {
            return null;
        }
        if (selection.PeriodEnd > cutoff)
        {
            throw new ArgumentException("A comparison cannot extend beyond its pinned cutoff.");
        }

        var currentSelection = selection with { Limit = RegisteredMetricSelection.DashboardMaximumRecords };
        var previousSelection = DashboardPeriodComparison.PreviousWindow(currentSelection);
        var current = await reports.ReadRegisteredMetricsForActorAsync(new(actor.Id), projection.Snapshot,
            currentSelection, null, token);
        if (current.Outcome == "refused_out_of_scope")
        {
            return null;
        }
        var previous = await reports.ReadRegisteredMetricsForActorAsync(new(actor.Id), projection.Snapshot,
            previousSelection, null, token);
        if (previous.Outcome == "refused_out_of_scope")
        {
            return null;
        }
        string? method = null;
        decimal? currentRevenue = null, previousRevenue = null;
        if (days > 1 && current.Outcome == "available" && previous.Outcome == "available" &&
            !current.Truncated && !previous.Truncated &&
            policy.Authorize(new(actor.Id), projection, new(EvidenceResource.Metrics,
                EvidencePurpose.MonitorPerformance, selection.ScopeId, selection.Measures[0])) is { } grant)
        {
            method = await query.ReadPeriodAggregationAsync(grant,
                current.Rows.Concat(previous.Rows).Select(row => row.Metric.QueryId)
                    .Distinct(StringComparer.Ordinal).ToArray(), token);
            if (method is null && selection.DimensionType is null &&
                selection.Measures[0] is "K_ORG_NET_REV" or "K_SAL_B2C_REV" or "K_MKT_REV")
            {
                var currentIds = current.Rows.Select(row => row.Metric.QueryId).Distinct(StringComparer.Ordinal).ToArray();
                var previousIds = previous.Rows.Select(row => row.Metric.QueryId).Distinct(StringComparer.Ordinal).ToArray();
                if (currentIds.Length == 1 && previousIds.Length == 1)
                {
                    method = "sum_exact_revenue";
                    currentRevenue = await query.ReadPeriodRevenueAsync(grant, currentSelection, currentIds[0], token);
                    previousRevenue = await query.ReadPeriodRevenueAsync(grant, previousSelection, previousIds[0], token);
                }
            }
            else if (method is null)
            {
                var currentIds = current.Rows.Select(row => row.Metric.QueryId).Distinct(StringComparer.Ordinal).ToArray();
                var previousIds = previous.Rows.Select(row => row.Metric.QueryId).Distinct(StringComparer.Ordinal).ToArray();
                if (currentIds.Length == 1 && previousIds.Length == 1)
                {
                    currentRevenue = await query.ReadPopulationPeriodAsync(grant, currentSelection, currentIds[0], token);
                    previousRevenue = await query.ReadPopulationPeriodAsync(grant, previousSelection, previousIds[0], token);
                    if (currentRevenue.HasValue || previousRevenue.HasValue)
                    {
                        method = monthToDate ? "registered_month_to_date" : "registered_population";
                    }
                }
            }
        }
        return DashboardPeriodComparison.Build(projection.Snapshot, cutoff, currentSelection, previousSelection,
            current, previous, method, currentRevenue, previousRevenue);
    }

    internal async Task<DashboardSalesTarget?> ReadSalesTargetAsync(DecisionActor actor,
        EvidenceProjection projection, string scopeId, CancellationToken token)
    {
        if (Access(actor, projection) is null || !CurrentlyAuthorized(actor, projection,
                new(EvidenceResource.SalesTarget, EvidencePurpose.MonitorPerformance, scopeId)) ||
            await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff)
        {
            return null;
        }

        var result = await evidence.ReadForActorAsync(new(actor.Id), projection.Snapshot,
            new(EvidenceResource.SalesTarget, EvidencePurpose.MonitorPerformance, scopeId), token);
        return DashboardSalesTarget.FromRead(projection.Snapshot, scopeId, cutoff, result);
    }

    internal async Task<WorkflowStateResponse?> ReadWorkflowsAsync(DecisionActor actor, EvidenceProjection projection,
        string scopeId, CancellationToken token, string? currentSnapshotId = null)
    {
        if (Access(actor, projection) is null || !CurrentlyAuthorized(actor, projection,
                new(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, scopeId)) ||
            await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff)
        {
            return null;
        }
        var result = await evidence.ReadForActorAsync(new(actor.Id), projection.Snapshot,
            new(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, scopeId), token);
        if (result.Outcome == "refused_out_of_scope")
        {
            return null;
        }
        var room = await ReadControlRoomAsync(actor, projection, scopeId, cutoff, currentSnapshotId, token);
        return new(projection.Snapshot, scopeId, cutoff, result.QueryId, result.Outcome,
            result.Rows.Select(ToStage).ToArray(), room);
    }

    private async Task<JsonElement?> ReadControlRoomAsync(DecisionActor actor, EvidenceProjection projection,
        string scopeId, DateOnly cutoff, string? currentSnapshotId, CancellationToken token)
    {
        var request = new EvidenceRequest(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, scopeId);
        var result = await evidence.ReadForActorAsync(new(actor.Id), projection.Snapshot, request, token,
            workflowControl: true);
        if (result.Outcome != "available" || result.Rows.Count != 1) return null;
        var selection = result.Rows[0];
        var visible = WorkflowAggregateScopes(actor, projection, scopeId);
        if (selection.GetProperty("organizationScopeId").GetString() != scopeId ||
            selection.GetProperty("snapshot").GetProperty("id").GetString() != projection.Snapshot.Id ||
            selection.GetProperty("snapshot").GetProperty("observationDate").Deserialize<DateOnly>() != cutoff ||
            selection.GetProperty("versions").GetProperty("organization").GetString() != projection.Snapshot.OrganizationVersion ||
            !WorkflowPayloadScopes(selection).All(visible.Contains))
        {
            return null;
        }
        var identities = new List<JsonElement> { selection.GetProperty("snapshot") };
        // Date discovery is bounded and returns revisions only from a valid, authorized historical chain.
        if (currentSnapshotId is not null &&
            await query.ReadProjectionAsync(currentSnapshotId, token) is { } current &&
            await query.ReadCutoffAsync(current.Snapshot.Id, token) is { } currentCutoff &&
            Access(actor, current) is not null && CurrentlyAuthorized(actor, current, request))
        {
            var start = currentCutoff.AddDays(-30);
            foreach (var date in await query.ReadWorkflowDatesAsync(start, currentCutoff, token))
            {
                if (date.SnapshotId == projection.Snapshot.Id) continue;
                if (await query.ReadProjectionAsync(date.SnapshotId, token) is not { } pinned ||
                    Access(actor, pinned) is null || !CurrentlyAuthorized(actor, pinned, request))
                    continue;
                var identity = await evidence.ReadForActorAsync(new(actor.Id), pinned.Snapshot, request, token,
                    workflowControl: true, identityOnly: true);
                var allowed = WorkflowAggregateScopes(actor, pinned, scopeId);
                if (identity.Outcome == "available" && identity.Rows.Count == 1 &&
                    identity.Rows[0].GetProperty("snapshot") is var pin &&
                    pin.GetProperty("id").GetString() == pinned.Snapshot.Id &&
                    pin.GetProperty("observationDate").Deserialize<DateOnly>() == date.Date &&
                    identity.Rows[0].GetProperty("requiredScopes").EnumerateArray().All(scope => allowed.Contains(scope.GetString()!)))
                    identities.Add(pin);
            }
        }
        return JsonSerializer.SerializeToElement(new
        {
            selection, availableSnapshots = identities.OrderByDescending(item =>
                item.GetProperty("observationDate").GetString(), StringComparer.Ordinal)
                .ThenByDescending(item =>
                {
                    var arrival = item.GetProperty("sourceArrivalCutoff");
                    return arrival.GetProperty("kind").GetString() == "dataset-drop"
                        ? arrival.GetProperty("throughDate").GetString() : arrival.GetProperty("at").GetString();
                }, StringComparer.Ordinal)
                .ThenBy(item => item.GetProperty("id").GetString(), StringComparer.Ordinal).ToArray()
        });
    }

    private HashSet<string> WorkflowAggregateScopes(DecisionActor actor, EvidenceProjection pinned, string root)
    {
        var manager = new AuthenticatedManager(actor.Id);
        var scopes = policy.DescribeWorkflowAggregateScopes(manager, pinned, root).ToHashSet(StringComparer.Ordinal);
        scopes.IntersectWith(policy.DescribeWorkflowAggregateScopes(manager, CurrentAuthority(actor, pinned), root));
        return scopes;
    }

    private static IEnumerable<string> WorkflowPayloadScopes(JsonElement selection)
    {
        yield return selection.GetProperty("organizationScopeId").GetString()!;
        foreach (var population in selection.GetProperty("populations").EnumerateObject())
            yield return population.Value.GetProperty("scopeId").GetString()!;
        foreach (var workflow in selection.GetProperty("workflows").EnumerateArray())
        {
            foreach (var scope in workflow.GetProperty("scopeIds").EnumerateArray())
                yield return scope.GetString()!;
            foreach (var item in workflow.GetProperty("stages").EnumerateArray().Prepend(workflow))
            {
                var owner = item.GetProperty("ownership");
                if (owner.TryGetProperty("scopeId", out var assigned)) yield return assigned.GetString()!;
                if (owner.TryGetProperty("candidateScopeIds", out var candidates))
                    foreach (var candidate in candidates.EnumerateArray()) yield return candidate.GetString()!;
            }
        }
    }

    // Current authority is evaluated against the approved current organization.
    // This in-memory projection must never bind a database grant.
    private static EvidenceProjection CurrentAuthority(DecisionActor actor, EvidenceProjection pinned) =>
        new(pinned.Snapshot with { OrganizationVersion = actor.OrganizationVersion }, actor.Organization);

    private bool CurrentlyAuthorized(DecisionActor actor, EvidenceProjection pinned, EvidenceRequest request) =>
        policy.Authorize(new(actor.Id), CurrentAuthority(actor, pinned), request) is not null;

    private DashboardAccessContext? Access(DecisionActor actor, EvidenceProjection projection)
    {
        if (policy.DescribeDashboardAccess(new(actor.Id), CurrentAuthority(actor, projection)) is not { } current ||
            policy.DescribeDashboardAccess(new(actor.Id), projection) is not { } historical ||
            current.ScopeId != actor.ScopeId || historical.ScopeId != current.ScopeId ||
            historical.Role != current.Role || historical.OrganizationHierarchy is not { } hierarchy)
        {
            return null;
        }
        var allowed = current.VisibleScopes.Select(scope => scope.Id).ToHashSet(StringComparer.Ordinal);
        var scopes = historical.VisibleScopes.Where(scope => allowed.Contains(scope.Id)).ToArray();
        var visible = scopes.Select(scope => scope.Id).ToHashSet(StringComparer.Ordinal);
        var nodes = hierarchy.Nodes.Where(node => visible.Contains(node.Id))
            .Select(node => node.ParentId is not null && !visible.Contains(node.ParentId)
                ? node with { ParentId = null } : node).ToArray();
        var levels = nodes.Select(node => node.LevelId).ToHashSet(StringComparer.Ordinal);
        return historical with
        {
            VisibleScopes = scopes.Select(scope => scope.ParentId is not null && !visible.Contains(scope.ParentId)
                ? scope with { ParentId = null } : scope).ToArray(),
            OrganizationHierarchy = hierarchy with
            {
                Nodes = nodes, Levels = hierarchy.Levels.Where(level => levels.Contains(level.Id)).ToArray()
            }
        };
    }

    private static WorkflowStageView ToStage(JsonElement row)
    {
        int? NullableInt(string name) => row.GetProperty(name) is { ValueKind: JsonValueKind.Number } number
            ? number.GetInt32() : null;
        return new(row.GetProperty("workflow_id").GetString()!, row.GetProperty("stage").GetInt32(),
            row.GetProperty("period").Deserialize<DateOnly>(), NullableInt("within_sla"), NullableInt("sla_population"),
            row.GetProperty("median_hours") is { ValueKind: JsonValueKind.Number } hours
                ? hours.GetDecimal().ToString(CultureInfo.InvariantCulture) : null,
            NullableInt("backlog"), row.GetProperty("bottleneck").GetBoolean());
    }
}
