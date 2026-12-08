namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayReplayDecisionHistoryRow
{
    public string ReplayId { get; set; } = null!;
    public string InputId { get; set; } = null!;
    public Guid DecisionId { get; set; }
    public int BusinessDay { get; set; }
    public string GrantHash { get; set; } = null!;
    public string State { get; set; } = null!;
}
