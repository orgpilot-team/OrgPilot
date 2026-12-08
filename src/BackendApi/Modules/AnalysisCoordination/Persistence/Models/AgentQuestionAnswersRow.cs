namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentQuestionAnswersRow
{
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string CandidateRef { get; set; } = null!;
    public string ReceiptRef { get; set; } = null!;
    public Guid? QueryId { get; set; }
    public string? QueryHash { get; set; }
    public string Payload { get; set; } = null!;
    public string TraceId { get; set; } = null!;
    public DateTimeOffset AcceptedAt { get; set; }
    public string? ChartBundleJson { get; set; }
    public string? ChartBundleHash { get; set; }
}
