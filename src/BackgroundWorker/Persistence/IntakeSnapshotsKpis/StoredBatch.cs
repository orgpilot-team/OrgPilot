namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredBatch
{
    public string Id { get; init; } = null!;
    public int DropDay
    {
        get; init;
    }
    public string Payload { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}
