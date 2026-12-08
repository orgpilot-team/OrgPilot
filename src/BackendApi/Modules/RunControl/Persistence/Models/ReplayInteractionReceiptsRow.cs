namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayInteractionReceiptsRow
{
    public string RunId { get; set; } = null!;
    public string InputId { get; set; } = null!;
    public string Kind { get; set; } = null!;
    public string State { get; set; } = null!;
    public string? JobId { get; set; }
    public string? FailureCode { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
