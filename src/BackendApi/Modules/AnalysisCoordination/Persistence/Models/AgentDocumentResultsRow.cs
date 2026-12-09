namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentDocumentResultsRow
{
    public string JobId { get; set; } = null!;
    public string DocumentRef { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string CandidateRef { get; set; } = null!;
    public string ReceiptRef { get; set; } = null!;
    public string Payload { get; set; } = null!;
    public DateTimeOffset AcceptedAt { get; set; }
}
