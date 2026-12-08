namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayJobsRow
{
    public string RunId { get; set; } = null!;
    public string Stage { get; set; } = null!;
    public int Sequence { get; set; }
    public string State { get; set; } = null!;
    public DateTimeOffset AvailableAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public int Attempt { get; set; }
    public string? Result { get; set; }
    public string? Failure { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}
