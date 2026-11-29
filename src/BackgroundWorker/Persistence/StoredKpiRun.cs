namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredKpiRun
{
    public string Id { get; init; } = null!;
    public string SnapshotId { get; init; } = null!;
    public string DefinitionId { get; init; } = null!;
    public string KpiId { get; init; } = null!;
    public string Unit { get; init; } = null!;
    public int? Precision
    {
        get; init;
    }
    public string ProjectionHash { get; init; } = null!;
    public string Sql { get; init; } = null!;
    public string ResultHash { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}
