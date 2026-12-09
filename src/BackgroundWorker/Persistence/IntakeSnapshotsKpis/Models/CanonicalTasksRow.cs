namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class CanonicalTasksRow
{
    public string BatchId { get; set; } = null!;
    public int RecordNumber { get; set; }
    public string Key { get; set; } = null!;
    public DateOnly EffectiveDate { get; set; }
    public string SchemaVersion { get; set; } = null!;
    public string ArchiveSha256 { get; set; } = null!;
    public long ArchiveSize { get; set; }
    public string TaskId { get; set; } = null!;
    public string TeamId { get; set; } = null!;
    public string OwnerId { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public DateOnly DueDate { get; set; }
    public string TitleFa { get; set; } = null!;
    public string? BlockerFa { get; set; }
}
