namespace OrgPilot.BackendApi.Modules.IdentityAccess.Persistence.Models;

internal sealed class AccessMetricHistoryPointsRow
{
    public string SnapshotId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public DateOnly Period { get; set; }
    public string Measure { get; set; } = null!;
    public string DimensionType { get; set; } = null!;
    public string DimensionValue { get; set; } = null!;
    public decimal Value { get; set; }
    public string SourceQueryId { get; set; } = null!;
}
