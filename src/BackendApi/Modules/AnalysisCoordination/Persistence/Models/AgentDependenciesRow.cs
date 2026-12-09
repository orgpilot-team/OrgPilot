namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentDependenciesRow
{
    public string JobId { get; set; } = null!;
    public string PrerequisiteJobId { get; set; } = null!;
    public string Kind { get; set; } = null!;
}
