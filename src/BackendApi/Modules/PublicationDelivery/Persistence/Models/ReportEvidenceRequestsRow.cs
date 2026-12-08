namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportEvidenceRequestsRow
{
    public string JobId { get; set; } = null!;
    public int Ordinal { get; set; }
    public string RequestId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public string InputContextRef { get; set; } = null!;
    public string RequestHash { get; set; } = null!;
    public string? RequestJson { get; set; }
    public int MaximumRequests { get; set; }
    public Guid AuthorizationReceipt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
