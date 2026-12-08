namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessMetricHistoryManifestsRow
{
    public string SnapshotId { get; set; } = null!;
    public string ContentHash { get; set; } = null!;
}
