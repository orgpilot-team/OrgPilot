namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class StoredLongPeriodPopulationRow
{
    public string QueryId { get; set; } = null!;
    public string ResultHash { get; set; } = null!;
    public string Values { get; set; } = null!;
}
