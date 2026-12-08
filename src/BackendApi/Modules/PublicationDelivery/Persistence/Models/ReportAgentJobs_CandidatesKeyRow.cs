namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

// Key-only reference to a table managed by another context.
internal sealed class ReportAgentJobs_CandidatesKeyRow
{
    public string JobId { get; set; } = null!;
    public string CandidateRef { get; set; } = null!;
}
