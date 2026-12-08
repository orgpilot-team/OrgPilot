namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class StoredEffectAssessmentRow
{
    public string AssessmentId { get; set; } = null!;
    public Guid DecisionId { get; set; }
    public string ExecutionRef { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string SnapshotId { get; set; } = null!;
    public DateOnly EvaluatedThrough { get; set; }
    public string Status { get; set; } = null!;
    public string Assessment { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
