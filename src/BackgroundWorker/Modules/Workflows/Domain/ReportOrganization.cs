using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Modules.Workflows;

public sealed record ManagedScope(string Id, string? ParentId, string ManagerId);

public sealed class ReportOrganization
{
    private readonly IReadOnlyDictionary<string, ManagedScope> _scopes;
    internal OrganizationRevision Revision { get; }
    public IReadOnlyList<OrganizationManager> Managers
    {
        get;
    }
    public string Executive => _scopes["ORG"].ManagerId;

    public ReportOrganization(OrganizationRevision revision)
    {
        Revision = revision;
        _scopes = revision.Units.Select(unit => new ManagedScope(unit.Id, unit.ParentId, unit.ManagerId))
            .Concat(revision.Teams.Select(team => new ManagedScope(team.Id, team.UnitId, team.ManagerId)))
            .ToDictionary(scope => scope.Id, StringComparer.Ordinal);
        Managers = revision.Managers.OrderBy(manager => manager.Id, StringComparer.Ordinal).ToArray();
    }

    public string? Owner(string scopeId) => _scopes.GetValueOrDefault(scopeId)?.ManagerId;

    public string? ParentManager(string scopeId) =>
        _scopes.GetValueOrDefault(scopeId)?.ParentId is { } parent ? Owner(parent) : null;

    public bool Covers(string managerScope, string evidenceScope)
    {
        for (string? current = evidenceScope; current is not null; current = _scopes.GetValueOrDefault(current)?.ParentId)
        {
            if (current == managerScope)
            {
                return true;
            }
        }

        return false;
    }
}
