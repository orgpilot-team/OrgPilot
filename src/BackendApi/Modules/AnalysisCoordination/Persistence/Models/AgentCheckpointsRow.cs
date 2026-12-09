namespace OrgPilot.BackendApi.Modules.AnalysisCoordination.Persistence.Models;

internal sealed class AgentCheckpointsRow
{
    public string CheckpointId { get; set; } = null!;
    public string JobId { get; set; } = null!;
    public int AttemptNumber { get; set; }
    public long Sequence { get; set; }
    public string GraphVersion { get; set; } = null!;
    public string SchemaVersion { get; set; } = null!;
    public string InputContextRef { get; set; } = null!;
    public string State { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
}
