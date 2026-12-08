namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class CanonicalStaffAvailabilityRow
{
    public string BatchId { get; set; } = null!;
    public int RecordNumber { get; set; }
    public string Key { get; set; } = null!;
    public DateOnly EffectiveDate { get; set; }
    public string SchemaVersion { get; set; } = null!;
    public string ArchiveSha256 { get; set; } = null!;
    public long ArchiveSize { get; set; }
    public DateOnly Date { get; set; }
    public string StaffId { get; set; } = null!;
    public string TeamId { get; set; } = null!;
    public string Status { get; set; } = null!;
}
