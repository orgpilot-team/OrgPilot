namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentConversationSessionsRow
{
    public string SessionId { get; set; } = null!;
    public string ManagerId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string ScopeFingerprint { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
