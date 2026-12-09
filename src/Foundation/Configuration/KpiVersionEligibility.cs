namespace OrgPilot.Foundation.Configuration;

public static class KpiVersionEligibility
{
    public static Task<EligibleKpiVersion?> FindPinnedAsync(this IKpiVersionCatalog catalog,
        KpiVersionReference reference, CancellationToken cancellationToken = default) =>
        reference.ThresholdProof is { } proof
            ? catalog.FindOperationalEligibleAsync(reference.DefinitionId, proof, cancellationToken)
            : catalog.FindEligibleAsync(reference.DefinitionId, null, cancellationToken);
}
