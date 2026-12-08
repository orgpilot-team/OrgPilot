namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessRequestGrantsRow
{
    public int BackendPid { get; set; }
    public ulong TransactionId { get; set; }
    public string SnapshotId { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string ManagerId { get; set; } = null!;
    public string Resource { get; set; } = null!;
    public string Purpose { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
}
