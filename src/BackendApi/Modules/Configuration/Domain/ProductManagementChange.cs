using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record ProductOrganizationChange(IReadOnlyList<OrganizationUnit> Units,
    IReadOnlyList<OrganizationTeam> Teams, IReadOnlyList<OrganizationManager> Managers,
    IReadOnlyList<OrganizationStaff> Staff, IReadOnlyList<OrganizationLevelDefinition> LevelDefinitions,
    string BaseVersion, string PolicyVersion)
{
    internal const string Prefix = "product:organization:";
    internal OrganizationRevision Revision() => new(Units, Teams, Managers, Staff) { LevelDefinitions = LevelDefinitions };
}

internal sealed record ProductManagedKpiChange(string KpiId, string DefinitionVersion,
    OperationalThresholdProof ThresholdProof, ManagedKpiDraft Draft, string? BaseCandidateId,
    string? CurrentDefinitionId, string? RegistryBaseId, string? RegistryBaseReceipt,
    string OrganizationVersion, string PolicyVersion)
{
    internal const string Prefix = "product:kpi:";
}

internal sealed record ProductKpiAvailabilityChange(string KpiId, string DefinitionVersion,
    OperationalThresholdProof ThresholdProof, bool Disabled, string BaseCandidateId,
    string OrganizationVersion, string PolicyVersion)
{
    internal const string Prefix = "product:availability:";
}
