namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessCommandReceiptsRow
{
    public Guid CommandRecordId { get; set; }
    public string ManagerId { get; set; } = null!;
    public string SnapshotId { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string CommandKind { get; set; } = null!;
    public string Purpose { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string ResourceId { get; set; } = null!;
    public string Outcome { get; set; } = null!;
    public string CommandId { get; set; } = null!;
    public string TraceId { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
