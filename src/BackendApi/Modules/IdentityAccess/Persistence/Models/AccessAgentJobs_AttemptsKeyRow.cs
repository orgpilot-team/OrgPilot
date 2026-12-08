namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

// Key-only reference to a table managed by another context.
internal sealed class AccessAgentJobs_AttemptsKeyRow
{
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
}
