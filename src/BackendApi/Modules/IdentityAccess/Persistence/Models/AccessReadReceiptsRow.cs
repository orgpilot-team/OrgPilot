namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessReadReceiptsRow
{
    public Guid QueryId { get; set; }
    public string ManagerId { get; set; } = null!;
    public string SnapshotId { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string Resource { get; set; } = null!;
    public string Purpose { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string? Measure { get; set; }
    public string Outcome { get; set; } = null!;
    public string ResultHash { get; set; } = null!;
    public string TraceId { get; set; } = null!;
    public string? QuestionId { get; set; }
    public string? ValidatedSql { get; set; }
    public string? AgentJobId { get; set; }
    public int? AgentAttemptNumber { get; set; }
}
