namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredParityReceipt
{
    public string Id { get; init; } = null!;
    public string DefinitionId { get; init; } = null!;
    public string SnapshotId { get; init; } = null!;
    public string ProjectionHash { get; init; } = null!;
    public string ReferenceSqlHash { get; init; } = null!;
    public string PostgreSqlHash { get; init; } = null!;
    public int ReferenceCount
    {
        get; init;
    }
    public int ProductCount
    {
        get; init;
    }
    public bool Passed
    {
        get; init;
    }
    public string[] Differences { get; init; } = null!;
    public string ReferenceResultHash { get; init; } = null!;
    public string ProductResultHash { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}
