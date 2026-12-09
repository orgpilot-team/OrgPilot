namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Only bounded aggregate results and pinned definition metadata cross this port.
internal sealed record NativePreviewPoint(DateOnly Period, string? Value);
internal sealed record NativeCatalogEntry(string KpiId, string DefinitionId, string Label, string Unit,
    int? Precision, string? Target, string? Warn, string? Crit);
