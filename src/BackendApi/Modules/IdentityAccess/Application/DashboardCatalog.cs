namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Pinned, verified scalar KPI metadata; never exposes SQL or expands a scope grant.
internal sealed record DashboardCatalogEntry(string KpiId, string DefinitionId, string Label, string Unit,
    int Direction, string Rule, string Window, string? Target, string? Warn, string? Crit,
    DateOnly? HistoryStart, string? ReferenceStatus, string? ThresholdStatus, string SourceQueryId,
    string? Baseline = null, string? Numerator = null, string? Population = null);
internal sealed record DashboardCatalogResponse(EvidenceSnapshot Snapshot, string ScopeId, DateOnly Cutoff,
    IReadOnlyList<DashboardCatalogEntry> Items);
internal sealed record DashboardWorkloadRow(string MemberId, int OpenTasks);
internal sealed record DashboardWorkloadResponse(EvidenceSnapshot Snapshot, string ScopeId, DateOnly Cutoff,
    string Outcome, IReadOnlyList<DashboardWorkloadRow> Rows);

internal sealed record DashboardScopeMetric(DashboardCatalogEntry Definition, DateOnly From,
    IReadOnlyList<DashboardHistoryResponse> HistoryPages, IReadOnlyList<DashboardPeriodComparison> Comparisons);
internal sealed record DashboardScopeResponse(EvidenceSnapshot Snapshot, string ScopeId, DateOnly Cutoff,
    IReadOnlyList<DashboardScopeMetric> Items, string? NextCursor);
