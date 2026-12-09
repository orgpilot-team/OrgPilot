namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class StoredPeriodRevenueRow
{
    public string QueryId { get; set; } = null!;
    public string ResultHash { get; set; } = null!;
    public string Amounts { get; set; } = null!;
}
