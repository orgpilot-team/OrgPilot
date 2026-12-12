using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record ScopedMetricDimension(string Measure, string DimensionType);

// Question delivery may discover pinned metadata and verify exact chart rows.
// Every evidence read still requires the existing independently issued grant.
internal interface IQuestionEvidencePort : INativeKpiCatalogPort
{
    Task<EvidenceProjection?> ReadLatestProjectionAsync(CancellationToken cancellationToken);
    Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken);
    Task<EvidenceProjection?> ReadProjectionAtCutoffAsync(DateOnly cutoff, CancellationToken cancellationToken);
    Task<DateOnly?> ReadCutoffAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<DashboardCatalogEntry>> ReadDashboardCatalogAsync(EvidenceGrant grant, CancellationToken token);
    Task<IReadOnlyList<ScopedMetricDimension>> ReadQuestionDimensionsAsync(EvidenceGrant grant, DateOnly cutoff,
        int limit, CancellationToken token);
    Task<ScopedReportDefinition?> ReadReportDefinitionAsync(EvidenceGrant grant, string queryId,
        CancellationToken cancellationToken);
    Task<bool> VerifyQuestionChartRowsAsync(EvidenceGrant grant, string sourceQueryId,
        IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> rows, CancellationToken cancellationToken);
}
