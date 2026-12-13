using System.Globalization;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed class DecisionImpactService(PostgreSqlDecisionFollowUpStore decisions, AccessPolicy policy,
    PostgreSqlScopedQuery evidence, IConfiguration configuration)
{
    private sealed record ImpactRead(DecisionImpactResponse Response, EvidenceGrant? Grant = null,
        HomeAssessmentKey? Key = null);

    internal async Task<IReadOnlyDictionary<Guid, DecisionImpactListState>> ReadSummariesAsync(DecisionActor actor,
        EvidenceProjection? current, IEnumerable<DecisionFollowUp> visibleDecisions, CancellationToken token)
    {
        var cutoff = current is null ? null : await evidence.ReadCutoffAsync(current.Snapshot.Id, token);
        var reads = visibleDecisions.Select(decision => Describe(actor, decision, current, cutoff))
            .ToDictionary(read => read.Response.DecisionId);
        var summaries = new Dictionary<Guid, StoredHomeAssessmentSummary>();
        foreach (var group in reads.Values.Where(read => read.Key is not null).GroupBy(read => read.Grant!))
        {
            foreach (var keys in group.Select(read => read.Key!).Chunk(100))
            {
                var batch = await evidence.ReadHomeImpactSummariesAsync(group.Key, keys, token);
                foreach (var (id, summary) in batch)
                {
                    summaries.Add(id, summary);
                }
            }
        }
        var cards = reads.ToDictionary(item => item.Key, item => ToCard(item.Value.Response));
        var manager = new AuthenticatedManager(actor.Id);
        foreach (var group in summaries.GroupBy(item => item.Value.Assessment.Snapshot))
        {
            var pin = current?.Snapshot == group.Key ? current : await evidence.ReadProjectionAsync(group.Key.Id, token);
            if (pin is null || pin.Snapshot != group.Key)
            {
                continue;
            }
            var authorized = group.Where(item => CanReadAssessment(manager, pin, reads[item.Key].Response));
            foreach (var scope in authorized.GroupBy(item => reads[item.Key].Response.Criterion!.Target.EntityId))
            {
                var definitions = new Dictionary<string, ScopedReportDefinition>(StringComparer.Ordinal);
                foreach (var queryIds in scope.Select(item => item.Value.TargetQueryId).OfType<string>()
                    .Distinct(StringComparer.Ordinal).Chunk(100))
                {
                    var batch = await evidence.ReadVerifiedImpactDefinitionsAsync(Grant(manager, pin, scope.Key)!, queryIds, token);
                    foreach (var (id, definition) in batch)
                    {
                        definitions.Add(id, definition);
                    }
                }
                foreach (var (id, summary) in scope)
                {
                    var definition = summary.TargetQueryId is { } queryId ? definitions.GetValueOrDefault(queryId) : null;
                    cards[id] = ToCard(reads[id].Response, summary, definition);
                }
            }
        }
        return cards;
    }

    internal async Task<DecisionImpactResponse?> ReadAsync(DecisionActor actor, Guid id, EvidenceProjection? current,
        string? assessmentId, CancellationToken token)
    {
        if (await decisions.ReadDecisionAsync(id, token) is not { } decision ||
            DecisionFollowUpService.Project(actor, decision) is null)
        {
            return null;
        }
        var cutoff = current is null ? null : await evidence.ReadCutoffAsync(current.Snapshot.Id, token);
        var read = Describe(actor, decision, current, cutoff);
        var response = read.Response;
        if (read.Grant is not { } grant || read.Key is not { } key || response.Criterion is not { } criterion)
        {
            return response;
        }
        var rows = await evidence.ReadHomeAssessmentsAsync(grant, key, token);
        var page = rows.Take(100).ToArray();
        if (page is not [var latest, ..])
        {
            return response;
        }
        var selected = assessmentId is null ? latest : page.SingleOrDefault(row => row.Id == assessmentId);
        var manager = new AuthenticatedManager(actor.Id);
        DecisionAssessmentDetails? details = null;
        if (selected is not null && await evidence.ReadProjectionAsync(selected.Snapshot.Id, token) is { } pinned &&
            pinned.Snapshot == selected.Snapshot && CanReadAssessment(manager, pinned, response))
        {
            details = await ReadDetailsAsync(manager, pinned, selected, criterion, key.ExecutionRef, token);
        }
        return response with
        {
            Availability = selected is null ? "unavailable" : details is null ? "withheld" : "available",
            MeasurementState = MeasurementState(response, latest.Outcome),
            Latest = Summary(latest),
            HistoryCoverage = rows.Count > 100 ? "bounded" : "authorized_lookback",
            History = page.Select(Summary).ToArray(),
            Selected = details
        };
    }

    private ImpactRead Describe(DecisionActor actor, DecisionFollowUp decision, EvidenceProjection? current,
        DateOnly? cutoff)
    {
        var id = Guid.Parse(decision.Review.Card.DecisionId);
        var scope = decision.Review.Card.ScopeId;
        var response = new DecisionImpactResponse(id, null, null, null, "withheld", "withheld", null, null,
            null, null, "withheld", [], null);
        if (!DecisionFollowUpService.CanReadAllTasks(actor, decision))
        {
            return new(response);
        }
        response = response with { Availability = "unavailable", MeasurementState = "unavailable",
            HistoryCoverage = "unavailable" };
        if (current is null)
        {
            return new(response);
        }
        var manager = new AuthenticatedManager(actor.Id);
        var criterion = decision.Review.Card.Criterion;
        if (current.Snapshot.OrganizationVersion != actor.OrganizationVersion ||
            decision.OrganizationVersion != actor.OrganizationVersion ||
            policy.Authorize(manager, current,
                new(EvidenceResource.DecisionEffects, EvidencePurpose.MonitorPerformance, scope)) is not { } grant ||
            criterion is not { MeasurementDays: >= 3 and <= 5 } || !CanReadCriteria(criterion, manager, current))
        {
            return new(response with
            {
                Availability = "withheld", MeasurementState = "withheld", HistoryCoverage = "withheld"
            });
        }
        response = response with { ScopeId = scope, Snapshot = current.Snapshot, Cutoff = cutoff, Criterion = criterion };
        var execution = decision.Tasks.SingleOrDefault(task => task.Plan.StartsMeasurement)?.History.LastOrDefault();
        if (execution?.Update.ExecutedAt is not { } actual)
        {
            return new(decision.Review.Status == DecisionReviewStatus.Confirmed
                ? response with { MeasurementState = "awaiting_execution" } : response);
        }

        var executionRef = execution.Update.CommandId.ToString();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["DecisionFollowUp:TimeZone"] ?? "Asia/Tehran");
        var anchor = LocalDate(actual, zone);
        var endsOn = anchor.AddDays(criterion.MeasurementDays - 1);
        response = response with { ExecutionRef = executionRef, MeasurementAnchor = actual,
            MeasurementState = actor.Today <= endsOn ? "awaiting_measurement" : "assessment_unavailable" };
        if (cutoff is null)
        {
            return new(response);
        }
        var recordedOn = LocalDate(execution.RecordedAt, zone);
        var through = cutoff.Value < actor.Today ? cutoff.Value : actor.Today.AddDays(-1);
        if (through < anchor || through < recordedOn)
        {
            return new(response);
        }
        return new(response, grant, new(id, executionRef, anchor, recordedOn, criterion.MeasurementDays, through));
    }

    private bool CanReadCriteria(DecisionSuccessCriterion criterion, AuthenticatedManager manager,
        EvidenceProjection projection) =>
        Grant(manager, projection, criterion.Target.EntityId) is not null &&
        Grant(manager, projection, criterion.Guardrail.EntityId) is not null &&
        (criterion.ComparisonPlan is not { } plan || Grant(manager, projection, plan.EntityId) is not null);

    private bool CanReadAssessment(AuthenticatedManager manager, EvidenceProjection projection, DecisionImpactResponse response) =>
        response.ScopeId is { } scope && response.Criterion is { } criterion &&
        policy.Authorize(manager, projection, new(EvidenceResource.DecisionEffects, EvidencePurpose.MonitorPerformance, scope)) is not null &&
        CanReadCriteria(criterion, manager, projection);

    private EvidenceGrant? Grant(AuthenticatedManager manager, EvidenceProjection projection, string scope) =>
        policy.Authorize(manager, projection, new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, scope));

    private async Task<DecisionAssessmentDetails> ReadDetailsAsync(AuthenticatedManager manager, EvidenceProjection pin,
        StoredHomeAssessment row, DecisionSuccessCriterion criterion, string executionRef, CancellationToken token)
    {
        var data = row.Data;
        var days = criterion.MeasurementDays;
        var start = data.MeasurementStartsOn;
        var baseline = new DecisionImpactWindow(start.AddDays(-days), start.AddDays(-1));
        var measurement = new DecisionImpactWindow(start, data.MeasurementEndsOn);
        var guardrail = data.Guardrail is { } guard && guard.KpiId == criterion.Guardrail.KpiId &&
            guard.DefinitionId == criterion.Guardrail.DefinitionId && guard.Limit == criterion.Guardrail.Value &&
            guard.ObservedOn == row.EvaluatedThrough ? guard : null;
        var target = await ReadMetricAsync(criterion.Target, data.TargetQueryId, token);
        var limit = await ReadMetricAsync(criterion.Guardrail, guardrail?.QueryId, token);
        var baselineValue = target.Unit is not null ? data.Baseline : null;
        var observedValue = target.Unit is not null ? data.Observed : null;
        var verifiedGuardrail = limit.Unit is not null ? guardrail : null;
        var adjustment = criterion.ComparisonPlan is { } plan && data.AdjustmentQueryId is { } adjustmentQuery &&
            await evidence.ReadReportDefinitionAsync(Grant(manager, pin, plan.EntityId)!, adjustmentQuery, token) is { } definition &&
            definition.DefinitionId == plan.DefinitionId && definition.KpiId == plan.KpiId &&
            definition.ScopeId == plan.EntityId ? adjustmentQuery : null;
        var lastDay = row.EvaluatedThrough < measurement.Through ? row.EvaluatedThrough : measurement.Through;
        DecisionImpactObservation[] observations = [];
        if (target.QueryId is not null && target.Unit is not null)
        {
            var selection = new RegisteredMetricSelection(target.ScopeId, [target.KpiId], baseline.From, lastDay,
                null, null, 10);
            var values = await evidence.ReadVerifiedMetricHistoryAsync(Grant(manager, pin, target.ScopeId)!, selection, token);
            observations = values.Select(value => value.Metric)
                .Where(metric => metric.QueryId == target.QueryId && metric.DefinitionId == target.DefinitionId &&
                    metric.Unit == target.Unit && metric.ScopeId == target.ScopeId && metric.KpiId == target.KpiId &&
                    metric.DimensionValue is null)
                .GroupBy(metric => metric.Period).Where(group => group.Count() == 1)
                .OrderBy(group => group.Key).Select(group => new DecisionImpactObservation(group.Key,
                    Exact(group.Single().Value)!)).ToArray();
        }
        var chart = new DecisionImpactChartEvidence(row.Snapshot, target.QueryId, target.DefinitionId, target.Unit, target.Limit,
            start, Exact(baselineValue), Exact(observedValue),
            baselineValue is not null && observedValue is not null ? "available" : "unavailable",
            observations.Length == 0 ? "unavailable" : observations.Length == lastDay.DayNumber - baseline.From.DayNumber + 1
                ? "complete_through_cutoff" : "partial", observations);
        var evidenceRefs = new[] { target.QueryId, limit.QueryId, adjustment }.OfType<string>()
            .Distinct(StringComparer.Ordinal).ToArray();
        var confounders = data.ConfounderRefs.Select(reference =>
        {
            var kind = reference.Split('/', 2)[0];
            var own = reference == $"confirmed-workload-adjustment/{executionRef}" ||
                reference == $"confirmed-comparable-adjustment/{executionRef}";
            return new DecisionImpactConfounder(kind, own ? reference : null, own ? "available" : "withheld");
        }).ToArray();
        return new(Summary(row), target, observedValue is not null ? data.TargetMet : null, limit,
            Exact(verifiedGuardrail?.Value), verifiedGuardrail?.ObservedOn, verifiedGuardrail?.Breached, baseline, measurement,
            days, Exact(observedValue - baselineValue), target.Unit is not null ? Exact(data.EstimatedChange) : null,
            target.Unit is not null ? data.EstimateUnit : null, data.Method switch
            {
                0 => "before_after",
                1 => "workload_normalized",
                2 => "comparable_case",
                _ => null
            }, data.AttributionConfidence, data.Assumptions, confounders, data.Limitation, evidenceRefs, chart);

        async Task<DecisionImpactMetric> ReadMetricAsync(DecisionMetricCriterion metric, string? queryId, CancellationToken ct)
        {
            var definitions = queryId is null ? null : await evidence.ReadVerifiedImpactDefinitionsAsync(
                Grant(manager, pin, metric.EntityId)!, [queryId], ct);
            var metadata = VerifiedDefinition(metric, queryId is null ? null : definitions?.GetValueOrDefault(queryId));
            return new(metric.KpiId, metric.EntityId, metric.DefinitionId, metadata?.Name, metadata?.Unit, metadata?.Direction,
                Exact(metric.Value)!, metric.Comparison, metadata is null ? null : queryId);
        }
    }

    private static DecisionAssessmentSummary Summary(StoredHomeAssessment row) =>
        new(row.Id, row.Snapshot, row.EvaluatedThrough, row.RecordedAt, row.Outcome);

    private static DecisionImpactListState ToCard(DecisionImpactResponse response, StoredHomeAssessmentSummary? summary = null,
        ScopedReportDefinition? definition = null)
    {
        var target = response.Criterion?.Target;
        var metadata = VerifiedDefinition(target, definition);
        var baseline = metadata is not null ? summary?.Baseline : null;
        var observed = metadata is not null ? summary?.Observed : null;
        return new(summary is null ? response.Availability : "available",
            MeasurementState(response, summary?.Assessment.Outcome), response.ScopeId, response.Snapshot, response.Cutoff,
            response.MeasurementAnchor, summary?.Assessment, target?.KpiId, metadata?.Name, metadata?.Unit, Exact(baseline),
            Exact(observed), Exact(target?.Value), Exact(observed - baseline), observed is not null ? summary?.TargetMet : null);
    }

    private static ScopedReportDefinition? VerifiedDefinition(DecisionMetricCriterion? metric, ScopedReportDefinition? metadata) =>
        metric is not null && metadata is not null && metadata.KpiId == metric.KpiId && metadata.ScopeId == metric.EntityId &&
        metadata.DefinitionId == metric.DefinitionId && !string.IsNullOrWhiteSpace(metadata.Unit) ? metadata : null;

    private static string MeasurementState(DecisionImpactResponse response, string? outcome) =>
        outcome is null or "too_early" ? response.MeasurementState : "assessed";

    private static string? Exact(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);

    private static DateOnly LocalDate(DateTimeOffset value, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, zone).DateTime);
}
