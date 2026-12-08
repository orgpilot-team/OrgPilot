namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

// Key-only reference to a table managed by another context.
internal sealed class ReportSignals_OccurrencesKeyRow
{
    public string ResultId { get; set; } = null!;
    public string EpisodeId { get; set; } = null!;
}
