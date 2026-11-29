namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredKpiPoint
{
    public string QueryId { get; init; } = null!;
    public int Ordinal
    {
        get; init;
    }
    public DateOnly Date
    {
        get; init;
    }
    public string? Dimension
    {
        get; init;
    }
    public decimal? Value
    {
        get; init;
    }
    public string Status { get; init; } = null!;
}
