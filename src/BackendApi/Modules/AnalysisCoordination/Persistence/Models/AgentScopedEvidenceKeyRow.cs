namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

// Key-only relationship reference; the other context owns the physical table.
internal sealed class AgentScopedEvidenceKeyRow
{
    public Guid QueryId { get; set; }
}
