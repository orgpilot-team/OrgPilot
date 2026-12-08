namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

// Key-only relationship reference; the other context owns the physical table.
internal sealed class AgentRunControlKeyRow
{
    public string Id { get; set; } = null!;
}
