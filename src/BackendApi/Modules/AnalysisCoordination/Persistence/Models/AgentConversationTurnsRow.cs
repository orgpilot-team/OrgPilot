namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentConversationTurnsRow
{
    public string SessionId { get; set; } = null!;
    public string ManagerId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string ScopeFingerprint { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string TurnId { get; set; } = null!;
    public long Ordinal { get; set; }
    public string ValidationReceiptRef { get; set; } = null!;
    public string Role { get; set; } = null!;
    public string Content { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
