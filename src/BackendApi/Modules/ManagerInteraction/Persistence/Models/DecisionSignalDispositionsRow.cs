namespace OrgPilot.BackendApi.Modules.ManagerInteraction.Persistence.Models;

internal sealed class DecisionSignalDispositionsRow
{
    public Guid CommandId { get; set; }
    public string EpisodeId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string ActorId { get; set; } = null!;
    public string Action { get; set; } = null!;
    public string? RecipientId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
}
