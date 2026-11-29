namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredSnapshot
{
    public string Id { get; init; } = null!;
    public int ReportDay
    {
        get; init;
    }
    public string Payload { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}
