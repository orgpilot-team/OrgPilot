namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayAttemptsRow
{
    public string RunId { get; set; } = null!;
    public string Stage { get; set; } = null!;
    public int Number { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? Outcome { get; set; }
    public string TraceId { get; set; } = null!;
}
