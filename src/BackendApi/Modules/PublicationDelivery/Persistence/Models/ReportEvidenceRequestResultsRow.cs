namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportEvidenceRequestResultsRow
{
    public string RequestId { get; set; } = null!;
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string ResultJson { get; set; } = null!;
    public string Provenance { get; set; } = null!;
    public Guid? ReadReceipt { get; set; }
    public string ResultHash { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
