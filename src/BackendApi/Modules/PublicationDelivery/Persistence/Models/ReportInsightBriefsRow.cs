namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportInsightBriefsRow
{
    public string Id { get; set; } = null!;
    public string ResultId { get; set; } = null!;
    public string EpisodeId { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
