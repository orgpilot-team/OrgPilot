using OrgPilot.BackgroundWorker.Modules.Kpi;

namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class StoredDefinition
{
    public string Id { get; init; } = null!;
    public string KpiId { get; init; } = null!;
    public string EntityId { get; init; } = null!;
    public string Name { get; init; } = null!;
    public string Unit { get; init; } = null!;
    public int Direction
    {
        get; init;
    }
    public string Rule { get; init; } = null!;
    public decimal? Target
    {
        get; init;
    }
    public decimal? Warn
    {
        get; init;
    }
    public decimal? Crit
    {
        get; init;
    }
    public int EscalateAfterDays
    {
        get; init;
    }
    public string? Dimension
    {
        get; init;
    }
    public string Owner { get; init; } = null!;
    public int? Precision
    {
        get; init;
    }
    public string ReferenceSql { get; init; } = null!;
    public string PostgreSql { get; init; } = null!;
    public string[] Dependencies { get; init; } = null!;
    public KpiWindow Window
    {
        get; init;
    }
    public string DictionaryHash { get; init; } = null!;
}
