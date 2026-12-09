namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessProjectionsRow
{
    public string SnapshotId { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public DateOnly Cutoff { get; set; }
    public string Organization { get; set; } = null!;
    public string ContentHash { get; set; } = null!;
}
