namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportWriterOutputsRow
{
    public string JobId { get; set; } = null!;
    public string ResultRef { get; set; } = null!;
    public string ReportId { get; set; } = null!;
    public string ValidationReceiptRef { get; set; } = null!;
    public string Narrative { get; set; } = null!;
    public DateTimeOffset AcceptedAt { get; set; }
}
