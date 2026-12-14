namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportPublicationValidationReceiptsRow
{
    public string ReceiptId { get; set; } = null!;
    public string VersionRef { get; set; } = null!;
    public string ContentHash { get; set; } = null!;
    public string EvidenceId { get; set; } = null!;
    public string ValidatorVersion { get; set; } = null!;
    public string PublicationReason { get; set; } = null!;
    public DateTimeOffset ValidatedAt { get; set; }
}
