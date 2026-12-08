namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

// Key-only reference to a table managed by another context.
internal sealed class ReportAgentJobs_AttemptsKeyRow
{
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
}
