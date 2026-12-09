namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models;

internal sealed class DecisionDecisionsRow
{
    public Guid Id { get; set; }
    public string AuthorId { get; set; } = null!;
    public string[] AffectedScopes { get; set; } = null!;
    public string[] Assignees { get; set; } = null!;
    public int Revision { get; set; }
    public string State { get; set; } = null!;
    public DateTimeOffset ChangedAt { get; set; }
}
