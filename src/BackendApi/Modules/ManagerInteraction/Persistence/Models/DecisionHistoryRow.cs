namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models;

internal sealed class DecisionHistoryRow
{
    public Guid DecisionId { get; set; }
    public int Revision { get; set; }
    public string ActorId { get; set; } = null!;
    public Guid OperationId { get; set; }
    public string State { get; set; } = null!;
    public DateTimeOffset RecordedAt { get; set; }
}
