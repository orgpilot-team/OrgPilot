namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentJobsRow
{
    public string JobId { get; set; } = null!;
    public string JobType { get; set; } = null!;
    public string? RunId { get; set; }
    public string LogicalKey { get; set; } = null!;
    public string InputContextRef { get; set; } = null!;
    public string TrustedContext { get; set; } = null!;
    public string State { get; set; } = null!;
    public DateTimeOffset DeadlineAt { get; set; }
    public DateTimeOffset AvailableAt { get; set; }
    public DateTimeOffset? PlanSealedAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public Guid? LeaseToken { get; set; }
    public int AttemptNumber { get; set; }
    public string? ResultRef { get; set; }
    public string? ValidationReceiptRef { get; set; }
    public string? FailureCode { get; set; }
    public string TraceId { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}
