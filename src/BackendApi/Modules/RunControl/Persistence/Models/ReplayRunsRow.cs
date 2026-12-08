namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayRunsRow
{
    public string Id { get; set; } = null!;
    public string ReplayId { get; set; } = null!;
    public int DropDay { get; set; }
    public string Plan { get; set; } = null!;
    public DateTimeOffset DueAt { get; set; }
    public string State { get; set; } = null!;
    public string TraceParent { get; set; } = null!;
}
