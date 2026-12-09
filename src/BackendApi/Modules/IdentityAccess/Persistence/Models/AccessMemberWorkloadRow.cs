namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessMemberWorkloadRow
{
    public string SnapshotId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string MemberId { get; set; } = null!;
    public int OpenTasks { get; set; }
}
