namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportAnalysisBlocksRow
{
    public string Id { get; set; } = null!;
    public string InsightBriefId { get; set; } = null!;
    public string ScopeFingerprint { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string InputContextRef { get; set; } = null!;
    public string ContractVersion { get; set; } = null!;
    public string AnalysisOutput { get; set; } = null!;
    public string AgentJobRef { get; set; } = null!;
    public string ValidationReceiptRef { get; set; } = null!;
    public int Version { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
