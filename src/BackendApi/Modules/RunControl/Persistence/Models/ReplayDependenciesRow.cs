namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayDependenciesRow
{
    public string RunId { get; set; } = null!;
    public string Stage { get; set; } = null!;
    public string Prerequisite { get; set; } = null!;
}
