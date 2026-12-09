namespace OrgPilot.BackendApi.Modules.RunControl.Persistence.Models;

internal sealed class ReplayRestatementResultsRow
{
    public string RunId { get; set; } = null!;
    public string OriginalRunId { get; set; } = null!;
    public string ResultId { get; set; } = null!;
    public string OriginalSnapshotId { get; set; } = null!;
    public string Reason { get; set; } = null!;
}
