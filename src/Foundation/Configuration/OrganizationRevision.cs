namespace OrgPilot.Foundation.Configuration;

public sealed record OrganizationUnit(string Id, string? ParentId, string ManagerId);
public sealed record OrganizationTeam(string Id, string UnitId, string ManagerId);
public sealed record OrganizationManager(string Id, string ScopeId);
public sealed record OrganizationStaff(string Id, string TeamId);
public sealed record OrganizationRevision(IReadOnlyList<OrganizationUnit> Units,
    IReadOnlyList<OrganizationTeam> Teams, IReadOnlyList<OrganizationManager> Managers,
    IReadOnlyList<OrganizationStaff> Staff);
public sealed record ManagerPriority(string ManagerId, IReadOnlyList<string> OrderedKpiIds);
