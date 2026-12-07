using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;

namespace OrgPilot.BackgroundWorker.Modules.DecisionEffects;

public sealed record ConfirmedEffectMetric(string KpiId, string EntityId, decimal Value,
    EffectComparison Comparison, string? DefinitionId);

public sealed record ConfirmedComparisonPlan(string Method, string KpiId, string EntityId, string? DefinitionId);

public sealed record ConfirmedEffectCriterion(ConfirmedEffectMetric Target, int MeasurementDays,
    ConfirmedEffectMetric Guardrail, ConfirmedComparisonPlan? ComparisonPlan = null);

public sealed record ExecutedDecisionEvidence(Guid DecisionId, string ScopeId, string ExecutionRef,
    DateTimeOffset ExecutedAt, ConfirmedEffectCriterion Criterion);

public interface IDecisionEffectStore
{
    Task<IReadOnlyList<ExecutedDecisionEvidence>> ReadAsync(string snapshotId, DateTimeOffset before,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ExecutedDecisionEvidence>> ReadReplayAsync(string replayId,string snapshotId,DateTimeOffset before,
        CancellationToken token) => throw new NotSupportedException("Replay effects require isolated evaluation storage.");

    Task SaveReplayAsync(string replayId, ExecutedDecisionEvidence source, string assessmentId,string status,
        EffectAssessment assessment,CancellationToken token) => throw new NotSupportedException("Replay effects require isolated evaluation storage.");

    Task SaveAsync(ExecutedDecisionEvidence source, string assessmentId, string status, EffectAssessment assessment,
        CancellationToken cancellationToken);
}

public sealed class DecisionEffectRun(IDecisionEffectStore store, IConfiguration configuration)
{
    internal async Task<IReadOnlyList<ApprovedFollowUpFact>> EvaluateAsync(ProjectionData projection,
        IReadOnlyList<KpiRun> runs, IReadOnlyDictionary<string, KpiDefinition> definitions,
        ReportOrganization organization, CancellationToken cancellationToken,string? replayId = null)
    {
        var snapshot = projection.Snapshot;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["DecisionFollowUp:TimeZone"] ?? "Asia/Tehran");
        var nextDay = snapshot.Cutoff.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var before = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(nextDay, zone), TimeSpan.Zero);
        var decisions = replayId is null ? await store.ReadAsync(snapshot.Id,before,cancellationToken) :
            await store.ReadReplayAsync(replayId,snapshot.Id,before,cancellationToken);
        var byDefinition = runs.ToDictionary(run => run.DefinitionId, StringComparer.Ordinal);
        var facts = new List<ApprovedFollowUpFact>();
        foreach (var execution in decisions)
        {
            if (organization.Owner(execution.ScopeId) is null ||
                !organization.Covers(execution.ScopeId, execution.Criterion.Target.EntityId) ||
                !organization.Covers(execution.ScopeId, execution.Criterion.Guardrail.EntityId))
            {
                continue;
            }

            var start = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(execution.ExecutedAt, zone).DateTime);
            var result = Assess(execution, start, snapshot.Id, snapshot.Cutoff, projection.Hash,
                definitions, byDefinition, DecisionComparisonEvidence.Select(execution, start, projection,
                    definitions, byDefinition, organization, decisions, zone));
            var status = ToReportStatus(result);
            var id = IntakeFingerprint.Of(new { execution.ExecutionRef, result, Evaluator = "decision-effect-v1" });
            if (replayId is null) await store.SaveAsync(execution,id,status,result,cancellationToken);
            else await store.SaveReplayAsync(replayId,execution,id,status,result,cancellationToken);
            facts.Add(new(id, execution.ScopeId, result.DecisionId, result.TargetQueryId,
                execution.Criterion.Target.KpiId, status, result.Guardrail is { } guardrail
                    ? new(guardrail.KpiId, guardrail.QueryId, guardrail.ObservedOn, guardrail.Value, guardrail.Limit,
                        guardrail.Breached)
                    : null, execution.Criterion.Target.EntityId, execution.ExecutionRef));
        }

        return facts;
    }

    public static EffectAssessment Assess(ExecutedDecisionEvidence execution, DateOnly start, string snapshotId,
        DateOnly cutoff, string projectionHash, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyDictionary<string, KpiRun> runs, EffectComparisonContext? comparison = null)
    {
        var criterion = execution.Criterion;
        var plan = new DecisionEffectPlan(execution.DecisionId.ToString(), start, criterion.MeasurementDays,
            Build(criterion.Target), Build(criterion.Guardrail));
        // An absent approved comparison does not establish that no campaign,
        // staffing change, or untreated-case difference affected the period.
        return DecisionEffectEvaluator.Evaluate(plan, snapshotId, projectionHash, cutoff, runs,
            comparison ?? new(false, [], null, null));

        EffectCriterion Build(ConfirmedEffectMetric metric)
        {
            var definition = definitions.GetValueOrDefault(metric.KpiId);
            var pinned = metric.DefinitionId is not null && definition?.Id == metric.DefinitionId
                && definition.EntityId == metric.EntityId ? definition.Id : "";
            return new(pinned, null, metric.Value, metric.Comparison);
        }
    }

    internal static string ToReportStatus(EffectAssessment assessment) => (assessment.Status, assessment.Direction) switch
    {
        (DecisionEffectStatus.Evaluated, EffectDirection.Improved) => "improved",
        (DecisionEffectStatus.Evaluated, EffectDirection.Worsened) => "worsened",
        (DecisionEffectStatus.Evaluated, EffectDirection.NoChange) => "no_change",
        (DecisionEffectStatus.TooEarly, _) => "too_early",
        (DecisionEffectStatus.NotIsolatable, _) => "not_isolatable",
        _ => "insufficient_data"
    };
}
