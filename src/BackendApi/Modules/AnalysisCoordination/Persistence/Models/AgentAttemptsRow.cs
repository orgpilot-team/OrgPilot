namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentAttemptsRow
{
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public Guid LeaseToken { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? Outcome { get; set; }
    public string TraceId { get; set; } = null!;
}
