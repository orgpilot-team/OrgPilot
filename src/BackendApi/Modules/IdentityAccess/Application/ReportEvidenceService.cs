using System.Collections.Immutable;
using System.Diagnostics;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using OrgPilot.ChartPresentation.Validation;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OrgPilot.Foundation.Configuration;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record StoredReportEvidence(string EvidenceId, DateOnly Cutoff, IReadOnlySet<string> QueryIds,
    JsonElement Numbers);

// Internal persisted bytes are not a validated presentation response.
internal sealed record StoredReportChartBundle(string VersionRef, string EvidenceId, string PolicyVersion,
    string ContentJson, string ContentHash);

internal sealed record ReportWorkflowReference(string ObservationId, string WorkflowId, int Stage);

internal sealed record ReportWorkflowEvidence(string ObservationId, JsonElement Result);

internal sealed record ReportEvidenceNumber(string ScopeId, string Measure, DateOnly Period, decimal Value,
    string SourceQueryId, string? DimensionType = null, string? DimensionValue = null);

internal sealed record ScopedReportEvidence(string ReportId, string EvidenceId, EvidenceSnapshot Snapshot,
    IReadOnlyList<ReportEvidenceNumber> Numbers, IReadOnlyList<ReportWorkflowEvidence> Workflows);

internal sealed record ScopedReportDefinition(string DefinitionId, string KpiId, string ScopeId,
    string Name, string Unit, int Direction, string Rule, decimal? Target, decimal? Warn, decimal? Crit,
    int? Precision, IReadOnlyList<string> Dependencies);

internal sealed record StoredCanonicalReport(string ResultId, int ReportDay, DateOnly Cutoff,
    JsonElement Candidate, JsonElement Evidence);

internal sealed record AgentCanonicalSource(StoredCanonicalReport Report, IReadOnlySet<string> VisibleScopeIds);

internal sealed record ReportEvidenceRead(Guid QueryId, string Outcome, ScopedReportEvidence? Evidence)
{
    // Backend-only source for assembling the model projection. Never serialize the raw internal report.
    [JsonIgnore]
    internal AgentCanonicalSource? Canonical { get; init; }
}

internal interface IReportEvidencePort : IScopedQueryPort
{
    Task<StoredReportEvidence?> ReadReportAsync(EvidenceGrant grant, string reportId, CancellationToken cancellationToken);
    Task<StoredReportChartBundle?> ReadChartBundleAsync(EvidenceGrant grant, string reportId, CancellationToken cancellationToken);
    Task<bool> VerifyChartPointsAsync(EvidenceGrant grant, string queryId, ChartSpec chart,
        DateOnly from, DateOnly through, CancellationToken cancellationToken);
    Task<ScopedReportDefinition?> ReadReportDefinitionAsync(EvidenceGrant grant, string queryId,
        CancellationToken cancellationToken);
    Task<bool> HasReportQueryCheckAsync(EvidenceGrant grant, string queryId, CancellationToken cancellationToken);
    Task<IReadOnlyList<VerifiedMetricEvidence>> ReadVerifiedMetricHistoryAsync(EvidenceGrant grant,
        RegisteredMetricSelection selection, CancellationToken cancellationToken);
    Task<StoredCanonicalReport?> ReadCanonicalAsync(EvidenceGrant grant, string reportId, CancellationToken cancellationToken);
    Task<IReadOnlyList<JsonElement>> ReadReportDrillsAsync(EvidenceGrant grant, DateOnly cutoff,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<ReportWorkflowReference>> ReadWorkflowReferencesAsync(EvidenceGrant grant, string reportId,
        CancellationToken cancellationToken);
}

internal sealed class ReportEvidenceService(IManagerIdentityResolver identities, AccessPolicy policy, IReportEvidencePort query,
    AuditService auditService)
{
    internal async Task<ReportEvidenceRead> ReadAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        string scopeId, string reportId, CancellationToken cancellationToken)
    {
        var actor = await identities.ResolveAsync(login, cancellationToken);
        return await ReadForActorAsync(actor, snapshot, scopeId, reportId, null, cancellationToken);
    }

    // Only the internal job bridge uses this path. It obtains the actor from the sealed job,
    // never from a Runtime-supplied identity or a fabricated interactive login.
    internal async Task<ReportEvidenceRead> ReadForActorAsync(AuthenticatedManager? actor, EvidenceSnapshot snapshot,
        string scopeId, string reportId, AgentJobFence? fence, CancellationToken cancellationToken,
        bool includeCanonical = false)
    {
        using var audit = new Activity("evidence.report-read").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();
        if (actor is null || snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            string.IsNullOrWhiteSpace(reportId) || reportId.Length > 200)
        {
            return new(id, "refused_out_of_scope", null);
        }

        var projection = await query.ReadProjectionAsync(snapshot.Id, cancellationToken);
        if (projection is null)
        {
            return new(id, "data_unavailable", null);
        }

        if (projection.Snapshot != snapshot || policy.AuthorizeReport(actor, projection, scopeId) is not { } grant ||
            policy.DescribeDashboardAccess(actor, projection) is not { } access)
        {
            return new(id, "refused_out_of_scope", null);
        }

        var stored = await query.ReadReportAsync(grant, reportId, cancellationToken);
        ScopedReportEvidence? evidence = null;
        AgentCanonicalSource? canonical = null;
        if (stored is not null)
        {
            var reportNumbers = ReadCandidateNumbers(stored);
            var hasDrills = reportNumbers.Any(number => number.Dimension is not null);
            var numbers = new List<ReportEvidenceNumber>();
            foreach (var scope in access.VisibleScopes)
            {
                var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, scope.Id);
                if (policy.Authorize(actor, projection, request) is { } metricGrant)
                {
                    var rows = await query.ReadAsync(metricGrant, cancellationToken);
                    AddProvenNumbers(rows, reportNumbers, scope.Id, stored.Cutoff, numbers);
                    if (hasDrills)
                    {
                        var drills = await query.ReadReportDrillsAsync(metricGrant, stored.Cutoff, cancellationToken);
                        AddProvenNumbers(drills, reportNumbers, scope.Id, stored.Cutoff, numbers);
                    }
                }
            }

            var workflowRequest = new EvidenceRequest(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, scopeId);
            ReportWorkflowEvidence[] workflows = [];
            if (policy.Authorize(actor, projection, workflowRequest) is { } workflowGrant)
            {
                var references = await query.ReadWorkflowReferencesAsync(workflowGrant, reportId, cancellationToken);
                if (references.Count > 0)
                {
                    var rows = await query.ReadAsync(workflowGrant, cancellationToken);
                    workflows = MatchWorkflows(references, rows, stored.Cutoff);
                }
            }
            evidence = new(reportId, stored.EvidenceId, snapshot, numbers, workflows);
            if ((includeCanonical || fence is not null) &&
                await query.ReadCanonicalAsync(grant, reportId, cancellationToken) is { } source)
            {
                canonical = new(source, access.VisibleScopes.Select(scope => scope.Id)
                    .ToHashSet(StringComparer.Ordinal));
            }
        }

        // A missing and an inaccessible report share the same response, so callers cannot probe report identifiers.
        var outcome = evidence switch
        {
            null => "refused_out_of_scope",
            { Numbers.Count: 0, Workflows.Count: 0 } => "data_unavailable",
            _ => "available"
        };
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(evidence)));
        await query.RecordAsync(new(id, actor.Id, snapshot, grant.Request, outcome, hash, audit.TraceId.ToHexString(),
            AgentJobId: fence?.JobId, AgentAttemptNumber: fence?.AttemptNumber), cancellationToken);
        await auditService.RecordAsync(new(AuditEventKind.EvidenceDelivery, actor.Id, snapshot.Id,
            snapshot.OrganizationVersion, snapshot.PolicyVersion, "report-package", "monitor-performance", scopeId,
            outcome, hash, null, null, null, audit.TraceId.ToHexString(), null), cancellationToken);
        return new(id, outcome, evidence) { Canonical = canonical };
    }

    internal async Task<ScopedReportDefinition?> ReadDefinitionForActorAsync(AuthenticatedManager actor,
        EvidenceSnapshot snapshot, AuthorizedReportMetric metric, CancellationToken cancellationToken)
    {
        if (snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            await query.ReadProjectionAsync(snapshot.Id, cancellationToken) is not { } projection ||
            projection.Snapshot != snapshot ||
            policy.Authorize(actor, projection, new(EvidenceResource.Metrics,
                EvidencePurpose.MonitorPerformance, metric.ScopeId)) is not { } grant)
        {
            return null;
        }

        var definition = await query.ReadReportDefinitionAsync(grant, metric.QueryId, cancellationToken);
        return definition is not null && definition.DefinitionId == metric.DefinitionId &&
            definition.KpiId == metric.KpiId && definition.ScopeId == metric.ScopeId &&
            definition.Name == metric.Label && definition.Unit == metric.Unit &&
            definition.Precision == metric.Precision ? definition : null;
    }

    // Reauthorize the report and its metric reads. Canonical content remains independently valid
    // when a chart cannot be verified. This method does not authorize a product route by itself.
    internal async Task<ChartBundle?> ReadValidatedChartBundleForActorAsync(AuthenticatedManager actor,
        EvidenceSnapshot snapshot, string scopeId, string reportId, CancellationToken cancellationToken)
    {
        if (snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            await query.ReadProjectionAsync(snapshot.Id, cancellationToken) is not { } projection ||
            projection.Snapshot != snapshot ||
            policy.AuthorizeReport(actor, projection, scopeId) is not { } reportGrant)
        {
            return null;
        }

        var report = await query.ReadReportAsync(reportGrant, reportId, cancellationToken);
        var stored = await query.ReadChartBundleAsync(reportGrant, reportId, cancellationToken);
        if (report is null || stored is null || stored.EvidenceId != report.EvidenceId ||
            stored.VersionRef != "report-version/" + reportId)
        {
            return null;
        }

        try
        {
            var bundle = ChartSpecSerializer.DeserializeBundle(stored.ContentJson);
            if (bundle.Policy is null || bundle.Policy.EffectiveVersion != stored.PolicyVersion ||
                bundle.Charts.IsDefault || bundle.UnavailableCharts.IsDefault)
            {
                return null;
            }
            bundle.Policy.Validate();
            // The initial published chart policy has a bounded set; invalid envelope or duplicate
            // identities invalidate the chart section, never the independently validated report.
            if (bundle.Charts.Length + (long)bundle.UnavailableCharts.Length > bundle.Policy.MaxCharts ||
                bundle.Charts.Any(c => c is null) || bundle.UnavailableCharts.Any(c => c is null) ||
                bundle.Charts.Select(c => c.ChartId).Concat(bundle.UnavailableCharts.Select(c => c.ChartId))
                    .Distinct(StringComparer.Ordinal).Count() != bundle.Charts.Length + bundle.UnavailableCharts.Length)
            {
                return null;
            }

            var source = new ChartSource("report", reportId, stored.VersionRef, scopeId, snapshot.Id);
            var valid = ImmutableArray.CreateBuilder<ChartSpec>();
            var unavailable = bundle.UnavailableCharts.ToBuilder();
            foreach (var chart in bundle.Charts)
            {
                var single = new ChartBundle(bundle.Policy, [chart], []);
                var error = ChartSpecValidator.ValidateBundle(single, source, report.EvidenceId, report.QueryIds);
                if (error is null &&
                    !await VerifyReportChartAsync(actor, projection, report, chart, bundle.Policy, cancellationToken))
                {
                    error = "invalid_lineage";
                }
                if (error is null)
                {
                    valid.Add(chart);
                }
                else
                {
                    unavailable.Add(new(chart.ChartId, error, "نمودار در دسترس نیست."));
                }
            }

            var result = new ChartBundle(bundle.Policy, valid.ToImmutable(), unavailable.ToImmutable());
            return ChartSpecValidator.ValidateBundle(result, source, report.EvidenceId, report.QueryIds) is null
                ? result : null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentOutOfRangeException or InvalidDataException)
        {
            return null;
        }
    }

    private async Task<bool> VerifyReportChartAsync(AuthenticatedManager actor, EvidenceProjection projection,
        StoredReportEvidence report, ChartSpec chart, ChartPolicy chartPolicy, CancellationToken cancellationToken)
    {
        // Only the two shapes produced by the current scheduled report policy can be delivered.
        // Other semantic types remain available to explicitly approved evidence adapters.
        if (chart.Type is not ("line" or "bar") || chart.Series.Length != 1 ||
            chart.TargetLine is not null || chart.EmptyStateFa is not null || chart.Categories.Length < 2 ||
            chart.ChartId != "kpi/" + chart.MeasureRef ||
            !chart.Categories.Select(c => c.Id).SequenceEqual(chart.Categories.Select(c => c.Id).Order(StringComparer.Ordinal)) ||
            chart.Categories.Where((c, i) => c.Order != i || c.LabelFa != c.Id).Any())
        {
            return false;
        }

        var series = chart.Series[0];
        var queryId = series.Points[0].Lineage.QueryId;
        if (series.Id != chart.MeasureRef || series.Order != 0 ||
            series.Points.Any(p => p.Lineage.QueryId != queryId || p.DisplayText is not null) ||
            policy.Authorize(actor, projection, new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance,
                chart.ScopeRef, chart.MeasureRef)) is not { } metricGrant)
        {
            return false;
        }

        var definition = await query.ReadReportDefinitionAsync(metricGrant, queryId, cancellationToken);
        if (definition is null || definition.KpiId != chart.MeasureRef ||
            definition.ScopeId != chart.ScopeRef || definition.Unit != chart.Unit ||
            definition.Precision != chart.Axis.DisplayPrecision ||
            definition.Name != chart.TitleFa || definition.Name != series.LabelFa)
        {
            return false;
        }

        // The query must be among the canonical report's registered measure/definition references.
        if (report.Numbers.ValueKind != JsonValueKind.Array ||
            !report.Numbers.EnumerateArray().Any(number =>
                number.GetProperty("KpiId").GetString() == chart.MeasureRef &&
                number.GetProperty("QueryId").GetString() == queryId &&
                number.GetProperty("DefinitionId").GetString() == definition.DefinitionId))
        {
            return false;
        }

        var from = chart.Type == "line" ? DateOnly.FromDayNumber(Math.Max(DateOnly.MinValue.DayNumber,
            report.Cutoff.DayNumber - chartPolicy.ReportTrendDays + 1)) : report.Cutoff;
        return await query.VerifyChartPointsAsync(metricGrant, queryId, chart, from, report.Cutoff, cancellationToken);
    }

    internal async Task<bool> VerifyReportQueriesForActorAsync(AuthenticatedManager actor,
        EvidenceSnapshot snapshot, IReadOnlyCollection<(string ScopeId, string QueryId)> references,
        CancellationToken cancellationToken)
    {
        if (references.Count == 0 || snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            await query.ReadProjectionAsync(snapshot.Id, cancellationToken) is not { } projection ||
            projection.Snapshot != snapshot)
        {
            return false;
        }

        foreach (var (scopeId, queryId) in references.Distinct())
        {
            if (string.IsNullOrWhiteSpace(queryId) ||
                policy.Authorize(actor, projection, new(EvidenceResource.Metrics,
                    EvidencePurpose.MonitorPerformance, scopeId)) is not { } grant ||
                !await query.HasReportQueryCheckAsync(grant, queryId, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    internal async Task<RegisteredMetricRead> ReadRegisteredMetricsForActorAsync(AuthenticatedManager actor,
        EvidenceSnapshot snapshot, RegisteredMetricSelection selection, AgentJobFence? fence,
        CancellationToken cancellationToken)
    {
        using var activity = new Activity("evidence.registered-metric-read").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();
        if (!selection.IsValid() || (selection.DashboardRead && fence is not null))
        {
            return new(id, "invalid_request", [], false);
        }

        var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance,
            selection.ScopeId, selection.Measures.Count == 1 ? selection.Measures[0] : null);
        if (snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            await query.ReadProjectionAsync(snapshot.Id, cancellationToken) is not { } projection ||
            projection.Snapshot != snapshot || policy.Authorize(actor, projection, request) is not { } grant)
        {
            return new(id, "refused_out_of_scope", [], false);
        }

        var fetched = await query.ReadVerifiedMetricHistoryAsync(grant, selection, cancellationToken);
        var rows = fetched.Take(selection.Limit).ToArray();
        var truncated = fetched.Count > rows.Length;
        var outcome = rows.Length == 0 ? "data_unavailable" : "available";
        var result = new RegisteredMetricRead(id, outcome, rows, truncated);
        var hash = result.ReceiptHash;
        await query.RecordAsync(new(id, actor.Id, snapshot, request, outcome, hash, activity.TraceId.ToHexString(),
            AgentJobId: fence?.JobId, AgentAttemptNumber: fence?.AttemptNumber), cancellationToken);
        await auditService.RecordAsync(new(AuditEventKind.EvidenceRead, actor.Id, snapshot.Id,
            snapshot.OrganizationVersion, snapshot.PolicyVersion, "metrics", "monitor-performance",
            selection.ScopeId, outcome, hash, null, null, null, activity.TraceId.ToHexString(), null),
            cancellationToken);
        return result;
    }

    internal async Task<IReadOnlySet<string>?> ReadDecisionOwnerScopesAsync(AuthenticatedManager actor,
        EvidenceSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            await query.ReadProjectionAsync(snapshot.Id, cancellationToken) is not { } projection ||
            projection.Snapshot != snapshot || policy.DescribeDashboardAccess(actor, projection) is not { } access)
        {
            return null;
        }

        // A proposed owner is an actual managed entity, not a staff ID or an
        // invented entity. Proposal eligibility is not decision confirmation.
        var visible = access.VisibleScopes.Select(scope => scope.Id).ToHashSet(StringComparer.Ordinal);
        return projection.Organization.Managers.Where(manager => visible.Contains(manager.ScopeId) &&
                policy.AuthorizeReport(new AuthenticatedManager(manager.Id), projection, manager.ScopeId) is not null)
            .Select(manager => manager.ScopeId).ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<(string Measure, string QueryId, string? Dimension, decimal Value)> ReadCandidateNumbers(
        StoredReportEvidence report)
    {
        HashSet<(string, string, string?, decimal)> numbers = [];
        foreach (var number in report.Numbers.EnumerateArray())
        {
            if (number.GetProperty("Status").GetString() == "available" &&
                number.GetProperty("Value").ValueKind == JsonValueKind.Number &&
                number.GetProperty("KpiId").GetString() is { } measure &&
                number.GetProperty("QueryId").GetString() is { } queryId && report.QueryIds.Contains(queryId))
            {
                numbers.Add((measure, queryId, number.GetProperty("Dimension").GetString(),
                    number.GetProperty("Value").GetDecimal()));
            }
        }

        return numbers;
    }

    private static void AddProvenNumbers(IReadOnlyList<JsonElement> rows,
        HashSet<(string Measure, string QueryId, string? Dimension, decimal Value)> reportNumbers,
        string scopeId, DateOnly cutoff, List<ReportEvidenceNumber> numbers)
    {
        foreach (var row in rows)
        {
            var dimensionType = row.TryGetProperty("dimension_type", out var type) ? type.GetString() : null;
            var dimensionValue = row.TryGetProperty("dimension_value", out var dimension) ? dimension.GetString() : null;
            if (row.GetProperty("scope_id").GetString() == scopeId && row.GetProperty("period").Deserialize<DateOnly>() == cutoff &&
                row.GetProperty("measure").GetString() is { } measure &&
                row.GetProperty("source_query_id").GetString() is { } queryId &&
                row.GetProperty("value").TryGetDecimal(out var value) &&
                reportNumbers.Contains((measure, queryId, dimensionValue, value)))
            {
                numbers.Add(new(scopeId, measure, cutoff, value, queryId, dimensionType, dimensionValue));
            }
        }
    }

    private static ReportWorkflowEvidence[] MatchWorkflows(IReadOnlyList<ReportWorkflowReference> references,
        IReadOnlyList<JsonElement> rows, DateOnly cutoff)
    {
        var matches = rows.Where(row => row.GetProperty("period").Deserialize<DateOnly>() == cutoff)
            .ToDictionary(row => (row.GetProperty("workflow_id").GetString(), row.GetProperty("stage").GetInt32()));
        return references.Where(reference => matches.ContainsKey((reference.WorkflowId, reference.Stage)))
            .Select(reference => new ReportWorkflowEvidence(reference.ObservationId,
                matches[(reference.WorkflowId, reference.Stage)])).ToArray();
    }
}
