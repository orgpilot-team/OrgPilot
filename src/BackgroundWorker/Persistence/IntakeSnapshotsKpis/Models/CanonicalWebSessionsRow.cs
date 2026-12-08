namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class CanonicalWebSessionsRow
{
    public string BatchId { get; set; } = null!;
    public int RecordNumber { get; set; }
    public string Key { get; set; } = null!;
    public DateOnly EffectiveDate { get; set; }
    public string SchemaVersion { get; set; } = null!;
    public string ArchiveSha256 { get; set; } = null!;
    public long ArchiveSize { get; set; }
    public DateOnly Date { get; set; }
    public string Channel { get; set; } = null!;
    public long Sessions { get; set; }
}
