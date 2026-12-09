namespace OrgPilot.Foundation.Configuration;

// The Configuration Service exposes only version references across the process boundary.
public sealed record OperationalThresholdProof(string CertifiedDefinitionId, string CertifiedReceiptId, string EntityId);

public sealed record KpiVersionReference(string KpiId, string DefinitionId)
{
    // Omit in legacy and Replay versions to preserve their canonical snapshot identities.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OperationalThresholdProof? ThresholdProof { get; init; }

    // An explicitly product-registered KPI may carry an availability tombstone.
    // Omitting false preserves existing and evaluation snapshot identities.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Disabled { get; init; }
}
public sealed record ManagerPriorityVersionReference(string ManagerId, string CandidateId);
public sealed record ConfigurationVersionReferences(int BusinessDay, string Version,
    string? OrganizationRevisionId, IReadOnlyList<KpiVersionReference> KpiVersions,
    IReadOnlyList<ManagerPriorityVersionReference> ManagerPriorities,
    IReadOnlyList<string> CandidateIds);
