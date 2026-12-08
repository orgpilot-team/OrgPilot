namespace OrgPilot.BackgroundWorker.Persistence.Models;

internal sealed class StoredReportQueryCheckRow
{
    public string QueryId { get; set; } = null!;
    public string ResultHash { get; set; } = null!;
    public DateTimeOffset CheckedAt { get; set; }
    public string TraceId { get; set; } = null!;
}
