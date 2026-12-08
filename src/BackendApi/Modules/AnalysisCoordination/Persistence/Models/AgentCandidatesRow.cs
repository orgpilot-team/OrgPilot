namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentCandidatesRow
{
    public string CandidateRef { get; set; } = null!;
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string CandidateKind { get; set; } = null!;
    public int Revision { get; set; }
    public string? PredecessorRef { get; set; }
    public string InputContextRef { get; set; } = null!;
    public string Payload { get; set; } = null!;
    public string PayloadHash { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public string TraceId { get; set; } = null!;
}
