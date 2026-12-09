namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessAuditEventsRow
{
    public long AuditEventId { get; set; }
    public string EventKind { get; set; } = null!;
    public string ManagerId { get; set; } = null!;
    public string SnapshotId { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string Resource { get; set; } = null!;
    public string Purpose { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string Outcome { get; set; } = null!;
    public string ResultHash { get; set; } = null!;
    public string? CommandId { get; set; }
    public string? QuestionId { get; set; }
    public string? ValidatedSql { get; set; }
    public string TraceId { get; set; } = null!;
    public string? ParentTraceId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
