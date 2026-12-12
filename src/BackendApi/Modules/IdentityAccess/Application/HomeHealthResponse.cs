namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record HomeHealthResponse(EvidenceSnapshot Snapshot, string ScopeId, DateOnly? Cutoff,
    IReadOnlyList<HomeHealthNode> Nodes);

internal sealed record HomeHealthNode(string Id, string? ParentId, string? DisplayName, HomeHealthEvidence Evidence);

internal sealed record HomeHealthCounts(int Catalog, int DistinctKpis, int Healthy, int Warning, int Critical);

internal sealed record HomeHealthEvidence(string Availability, string Coverage, decimal? Score, string Classification,
    int? HealthyKpiCount, int? WarningKpiCount, int? CriticalKpiCount, int? EvaluableKpiCount,
    int? ApplicableKpiCount, int? CatalogKpiCount)
{
    internal static HomeHealthEvidence Unavailable { get; } =
        new("unavailable", "unavailable", null, "unavailable", null, null, null, null, null, null);

    internal static HomeHealthEvidence FromCounts(HomeHealthCounts counts)
    {
        var (catalog, _, healthy, warning, critical) = counts;
        var evaluable = healthy + warning + critical;
        decimal? score = evaluable == 0 ? null : (100m * healthy + 50m * warning) / evaluable;
        var classification = score switch
        {
            >= 80m => "healthy",
            >= 50m => "warning",
            null => "unavailable",
            _ => "critical"
        };

        // The total applicable KPI population is unknown beyond this verified catalog.
        return new(evaluable > 0 ? "evaluable" : "unavailable", "verified_scalar_catalog", score, classification,
            healthy, warning, critical, evaluable, null, catalog);
    }
}
