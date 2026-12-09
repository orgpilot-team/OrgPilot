namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Only bounded aggregate results and pinned definition metadata cross this port.
internal sealed record NativePreviewPoint(DateOnly Period, string? Value);
internal sealed record NativeCatalogEntry(string KpiId, string DefinitionId, string Label, string Unit,
    int? Precision, string? Target, string? Warn, string? Crit);

// Application-owned read port for native aggregate discovery and preview. It does
// not issue grants or expose SQL execution outside the validated native grammar.
internal interface INativeKpiEvidencePort : INativeKpiCatalogPort
{
    Task<EvidenceProjection?> ReadLatestProjectionAsync(CancellationToken cancellationToken);
    Task<DateOnly?> ReadCutoffAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<NativePreviewPoint>> ReadNativePreviewAsync(EvidenceGrant grant,
        string canonicalSql, DateOnly from, DateOnly through, CancellationToken cancellationToken);
}

internal interface INativeKpiCatalogPort
{
    Task<IReadOnlyList<NativeCatalogEntry>> ReadNativeCatalogAsync(EvidenceGrant grant,
        string? after, int limit, CancellationToken cancellationToken);
}

internal sealed class NativePreviewTimeoutException(Exception innerException)
    : TimeoutException("The native KPI preview exceeded its database execution budget.", innerException);
