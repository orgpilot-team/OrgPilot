namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentDocumentReceiptsRow
{
    public string ReceiptRef { get; set; } = null!;
    public string ActorId { get; set; } = null!;
    public string RequestKey { get; set; } = null!;
    public string RunKey { get; set; } = null!;
    public string Payload { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
