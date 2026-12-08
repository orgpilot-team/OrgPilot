namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessMetricPointsRow
{
    public string SnapshotId { get; set; } = null!;
    public string Resource { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public DateOnly Period { get; set; }
    public string Measure { get; set; } = null!;
    public decimal Value { get; set; }
    public string? SourceQueryId { get; set; }
}
