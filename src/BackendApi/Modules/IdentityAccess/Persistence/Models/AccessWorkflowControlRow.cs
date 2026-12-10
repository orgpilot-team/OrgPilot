namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessWorkflowControlRow
{
    public string SnapshotId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string Payload { get; set; } = null!;
    public string ContentHash { get; set; } = null!;
}
