using OrgPilot.Foundation.Archive;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Scoped dashboard reads; the adapter remains responsible for the transaction-bound grant.
internal interface IDashboardEvidencePort
{
    Task<EvidenceProjection?> ReadLatestProjectionAsync(CancellationToken cancellationToken);
    Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken);
    Task<EvidenceProjection?> ReadProjectionAtCutoffAsync(DateOnly cutoff, CancellationToken token);
    Task<DateOnly?> ReadCutoffAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<(DateOnly Date, string SnapshotId, string? CorrectionReason)>> ReadDashboardDatesAsync(
        DateOnly from, DateOnly through, CancellationToken token);
    // Only the preferred revision is needed by existing dashboard consumers.
    // The Control Room additionally exposes the validated chain for a historical date.
    async Task<IReadOnlyList<(DateOnly Date, string SnapshotId)>> ReadWorkflowDatesAsync(
        DateOnly from, DateOnly through, CancellationToken token) =>
        (await ReadDashboardDatesAsync(from, through, token)).Select(row => (row.Date, row.SnapshotId)).ToArray();
    Task<IReadOnlyList<DashboardCatalogEntry>> ReadDashboardCatalogAsync(EvidenceGrant grant, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<DashboardCatalogEntry>>([]);
    Task<System.Text.Json.JsonElement> ReadHomeReviewAsync(EvidenceGrant grant, DateOnly[] eligibleDates, CancellationToken token);
    Task<HomeHealthCounts> ReadHomeHealthCountsAsync(EvidenceGrant grant, CancellationToken token);
    Task<(ArchiveReference? Units, ArchiveReference? Teams)> ReadHomeHealthLabelSourcesAsync(EvidenceGrant rootGrant,
        CancellationToken token);
    Task<HomeSignalSource?> ReadHomeSignalSourceAsync(EvidenceGrant grant, CancellationToken token);
    Task<string?> ReadPeriodAggregationAsync(EvidenceGrant grant, IReadOnlyList<string> queryIds,
        CancellationToken cancellationToken);
    Task<decimal?> ReadPeriodRevenueAsync(EvidenceGrant grant, RegisteredMetricSelection selection,
        string sourceQueryId, CancellationToken cancellationToken);
    Task<decimal?> ReadPopulationPeriodAsync(EvidenceGrant grant, RegisteredMetricSelection selection,
        string sourceQueryId, CancellationToken cancellationToken);
}

internal interface IPublishedReportReadPort
{
    Task<EvidenceProjection?> ReadLatestProjectionAsync(CancellationToken cancellationToken);
    Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ScopedPublishedReportVersion>> ReadPublishedReportVersionsAsync(EvidenceGrant grant,
        string? versionRef, string? beforeVersionRef, int limit, CancellationToken cancellationToken);
    Task<StoredPublishedReport?> ReadPublishedReportAsync(EvidenceGrant grant, string versionRef,
        CancellationToken cancellationToken);
}
