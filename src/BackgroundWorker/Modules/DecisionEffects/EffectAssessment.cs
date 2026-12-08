using OrgPilot.BackgroundWorker.Modules.Kpi;

namespace OrgPilot.BackgroundWorker.Modules.DecisionEffects;

public enum EffectComparison
{
    GreaterThan,
    AtLeast,
    LessThan,
    AtMost
}

public enum DecisionEffectStatus
{
    TooEarly,
    InsufficientData,
    NotIsolatable,
    Evaluated
}

public enum EffectDirection
{
    Improved,
    Worsened,
    NoChange
}

public enum EffectEstimationMethod
{
    BeforeAfter,
    WorkloadNormalized,
    ComparableCase
}

public sealed record EffectCriterion(string DefinitionId, string? Dimension, decimal Limit, EffectComparison Comparison);

public sealed record DecisionEffectPlan(string DecisionId, DateOnly MeasurementStartsOn, int MeasurementDays,
    EffectCriterion Target, EffectCriterion Guardrail);

public sealed record EffectSeries(KpiRun Run, string? Dimension);

// Comparators are already selected from approved evidence. The evaluator cannot infer a matching case
// or assume that confounders are absent merely because an evidence read returned no rows.
public sealed record EffectComparisonContext(bool Checked, IReadOnlyList<string> ConfounderRefs,
    EffectSeries? Workload, EffectSeries? UntreatedComparable);

public sealed record GuardrailAssessment(string KpiId, string DefinitionId, string QueryId, DateOnly ObservedOn,
    decimal Value, decimal Limit, bool Breached);

public sealed record EffectAssessment(string DecisionId, string SnapshotId, DateOnly Cutoff, DateOnly MeasurementStartsOn,
    DateOnly MeasurementEndsOn, DecisionEffectStatus Status, EffectDirection? Direction, bool? TargetMet,
    string? TargetQueryId, decimal? Baseline, decimal? Observed, decimal? EstimatedChange, string? EstimateUnit,
    EffectEstimationMethod? Method, IReadOnlyList<string> Assumptions, IReadOnlyList<string> ConfounderRefs,
    string? AttributionConfidence, string? AdjustmentQueryId, string? Limitation, GuardrailAssessment? Guardrail);
