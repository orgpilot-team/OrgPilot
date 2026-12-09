namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class CanonicalTicketsRow
{
    public string BatchId { get; set; } = null!;
    public int RecordNumber { get; set; }
    public string Key { get; set; } = null!;
    public DateOnly EffectiveDate { get; set; }
    public string SchemaVersion { get; set; } = null!;
    public string ArchiveSha256 { get; set; } = null!;
    public long ArchiveSize { get; set; }
    public string TicketId { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public string Category { get; set; } = null!;
    public string TeamId { get; set; } = null!;
    public string? OrderId { get; set; }
    public string Channel { get; set; } = null!;
    public string TextFa { get; set; } = null!;
}
