namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class CanonicalOrdersRow
{
    public string BatchId { get; set; } = null!;
    public int RecordNumber { get; set; }
    public string Key { get; set; } = null!;
    public DateOnly EffectiveDate { get; set; }
    public string SchemaVersion { get; set; } = null!;
    public string ArchiveSha256 { get; set; } = null!;
    public long ArchiveSize { get; set; }
    public string OrderId { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public string Channel { get; set; } = null!;
    public string City { get; set; } = null!;
    public string Category { get; set; } = null!;
    public long Items { get; set; }
    public long OrderValueToman { get; set; }
    public string CustomerId { get; set; } = null!;
    public string? CampaignId { get; set; }
    public DateTime? PromisedBy { get; set; }
}
