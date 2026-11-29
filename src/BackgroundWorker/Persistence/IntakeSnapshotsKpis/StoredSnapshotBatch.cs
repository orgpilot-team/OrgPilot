namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredSnapshotBatch
{
    public string SnapshotId { get; init; } = null!;
    public int Ordinal
    {
        get; init;
    }
    public string BatchId { get; init; } = null!;
}
