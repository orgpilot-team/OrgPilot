namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportExportReceiptsRow
{
    public string RelativePath { get; set; } = null!;
    public string ArtifactRef { get; set; } = null!;
    public string ContentHash { get; set; } = null!;
    public string TraceId { get; set; } = null!;
    public DateTimeOffset? ExportedAt { get; set; }
}
