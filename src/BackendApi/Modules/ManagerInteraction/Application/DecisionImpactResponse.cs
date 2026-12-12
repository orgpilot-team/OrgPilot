using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record StoredHomeAssessment(string Id, EvidenceSnapshot Snapshot, DateOnly EvaluatedThrough,
    string Outcome, DateTimeOffset RecordedAt, StoredHomeAssessmentData Data);
internal sealed record StoredHomeAssessmentData(DateOnly MeasurementStartsOn, DateOnly MeasurementEndsOn,
    bool? TargetMet, string? TargetQueryId, decimal? Baseline, decimal? Observed, decimal? EstimatedChange,
    string? EstimateUnit, int? Method, IReadOnlyList<string> Assumptions, IReadOnlyList<string> ConfounderRefs,
    string? AttributionConfidence, string? AdjustmentQueryId, string? Limitation, StoredHomeGuardrail? Guardrail);
internal sealed record StoredHomeGuardrail(string KpiId, string DefinitionId, string QueryId, DateOnly ObservedOn,
    decimal Value, decimal Limit, bool Breached);
internal sealed record HomeAssessmentKey(Guid DecisionId, string ExecutionRef, DateOnly Anchor, DateOnly RecordedOn,
    int Duration, DateOnly Through);

internal sealed record DecisionAssessmentSummary(string Id, EvidenceSnapshot Snapshot, DateOnly EvaluatedThrough,
    DateTimeOffset RecordedAt, string Outcome);
internal sealed record StoredHomeAssessmentSummary(DecisionAssessmentSummary Assessment, string? TargetQueryId,
    decimal? Baseline, decimal? Observed, bool? TargetMet);
internal sealed record DecisionImpactListState(string Availability, string MeasurementState, string? ScopeId,
    EvidenceSnapshot? Snapshot, DateOnly? Cutoff, DateTimeOffset? MeasurementAnchor, DecisionAssessmentSummary? Latest,
    string? TargetKpiId, string? TargetLabel, string? Unit, string? Baseline, string? Observed,
    string? TargetValue, string? ObservedChange, bool? TargetMet);
internal sealed record DecisionImpactMetric(string KpiId, string ScopeId, string? DefinitionId, string? Label,
    string? Unit, int? Direction, string Limit, DecisionMetricComparison Comparison, string? QueryId);
internal sealed record DecisionImpactWindow(DateOnly From, DateOnly Through);
internal sealed record DecisionImpactObservation(DateOnly Date, string Value);
internal sealed record DecisionImpactChartEvidence(EvidenceSnapshot Snapshot, string? QueryId, string? DefinitionId,
    string? Unit, string Target, DateOnly MeasurementStartsOn, string? Baseline, string? After,
    string AggregateAvailability, string ObservationCoverage, IReadOnlyList<DecisionImpactObservation> Observations);
internal sealed record DecisionImpactConfounder(string Kind, string? Reference, string DetailsAvailability);
internal sealed record DecisionAssessmentDetails(DecisionAssessmentSummary Assessment, DecisionImpactMetric Target,
    bool? TargetMet, DecisionImpactMetric Guardrail, string? GuardrailObservation, DateOnly? GuardrailObservedOn,
    bool? GuardrailBreached, DecisionImpactWindow BaselineWindow, DecisionImpactWindow MeasurementWindow,
    int MeasurementDays, string? ObservedChange, string? EstimatedEffect, string? EstimateUnit, string? Method,
    string? Confidence, IReadOnlyList<string> Assumptions, IReadOnlyList<DecisionImpactConfounder> Confounders,
    string? Limitation, IReadOnlyList<string> EvidenceQueryIds, DecisionImpactChartEvidence Chart);
internal sealed record DecisionImpactResponse(Guid DecisionId, string? ScopeId, EvidenceSnapshot? Snapshot,
    DateOnly? Cutoff, string Availability, string MeasurementState, string? ExecutionRef, DateTimeOffset? MeasurementAnchor,
    DecisionSuccessCriterion? Criterion, DecisionAssessmentSummary? Latest, string HistoryCoverage,
    IReadOnlyList<DecisionAssessmentSummary> History, DecisionAssessmentDetails? Selected);
