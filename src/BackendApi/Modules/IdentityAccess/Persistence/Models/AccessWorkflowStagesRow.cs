namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessWorkflowStagesRow
{
    public string SnapshotId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string WorkflowId { get; set; } = null!;
    public int Stage { get; set; }
    public DateOnly Period { get; set; }
    public int? WithinSla { get; set; }
    public int? SlaPopulation { get; set; }
    public decimal? MedianHours { get; set; }
    public int? Backlog { get; set; }
    public bool Bottleneck { get; set; }
}
