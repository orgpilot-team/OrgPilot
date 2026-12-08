namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayReplayEffectAssessmentsRow
{
    public string ReplayId { get; set; } = null!;
    public string AssessmentId { get; set; } = null!;
    public Guid DecisionId { get; set; }
    public string ScopeId { get; set; } = null!;
    public string ExecutionRef { get; set; } = null!;
    public string SnapshotId { get; set; } = null!;
    public DateOnly EvaluatedThrough { get; set; }
    public string Status { get; set; } = null!;
    public string Assessment { get; set; } = null!;
}
