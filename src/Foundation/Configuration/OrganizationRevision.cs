using System.Text.Json.Serialization;

namespace OrgPilot.Foundation.Configuration;

public sealed record OrganizationUnit(string Id, string? ParentId, string ManagerId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LevelId { get; init; }
}
public sealed record OrganizationTeam(string Id, string UnitId, string ManagerId)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LevelId { get; init; }
}
public sealed record OrganizationManager(string Id, string ScopeId);
public sealed record OrganizationStaff(string Id, string TeamId);
public sealed record OrganizationRevision(IReadOnlyList<OrganizationUnit> Units,
    IReadOnlyList<OrganizationTeam> Teams, IReadOnlyList<OrganizationManager> Managers,
    IReadOnlyList<OrganizationStaff> Staff)
{
    // Stored as part of the approved versioned organization configuration. Omitting these
    // additive fields preserves legacy snapshot/candidate identities and their defaults.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<OrganizationLevelDefinition>? LevelDefinitions { get; init; }
}
public sealed record ManagerPriority(string ManagerId, IReadOnlyList<string> OrderedKpiIds);
