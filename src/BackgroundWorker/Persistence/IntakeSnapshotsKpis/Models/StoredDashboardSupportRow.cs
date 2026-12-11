namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class StoredDashboardSupportRow
{
    public string QueryId { get; set; } = null!;
    public string ResultHash { get; set; } = null!;
    public decimal? Baseline { get; set; }
    public string? Status { get; set; }
    public long? Numerator { get; set; }
    public long? Population { get; set; }
}
