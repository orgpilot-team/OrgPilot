using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// The identity resolver maps a verified login to this product identity before the policy reads the organization.
internal sealed record AuthenticatedManager(string Id);

internal sealed record EvidenceSnapshot(string Id, string OrganizationVersion, string PolicyVersion);

internal enum EvidenceResource { Metrics, Workflow, Workload, WorkloadTotals, SalesTarget, ReportPackage, ArchiveReference, DecisionEffects, HomeHealth }

internal enum EvidencePurpose { MonitorPerformance, MonitorWorkflows, ManageWorkload }

internal enum ManagementRole { SeniorManager, UnitManager, TeamSupervisor }

internal enum ManagedScopeType { Organization, Unit, Team }

internal sealed record EvidenceRequest(EvidenceResource Resource, EvidencePurpose Purpose, string ScopeId,
    string? Measure = null);

internal sealed record EvidenceProjection(EvidenceSnapshot Snapshot, OrganizationRevision Organization);

internal sealed record EvidenceGrant(string ManagerId, EvidenceSnapshot Snapshot, EvidenceRequest Request);

internal sealed record DashboardScope(string Id, string? ParentId);

internal sealed record DashboardHierarchyView(string ManagedLevelId, string PresentationClassification,
    IReadOnlyList<OrganizationLevelDefinition> Levels, IReadOnlyList<OrganizationHierarchyNode> Nodes);

internal sealed record DashboardAccessContext(ManagementRole Role, ManagedScopeType ManagedScopeType, string ScopeId,
    EvidenceSnapshot Snapshot, IReadOnlyList<DashboardScope> VisibleScopes)
{
    internal DashboardHierarchyView? OrganizationHierarchy { get; init; }
}
internal sealed record ProductPageAccess(string State, IReadOnlyList<string> Capabilities,
    DashboardAccessContext? Dashboard);

// A command is an authorized write intent. The actor, purpose and resource scope come from the
// pinned organization, never from the request body or the route.
internal enum CommandKind { ManagerPriority, KpiThreshold, OrganizationRevision }

internal enum CommandPurpose { ConfigureManagement }

internal sealed record CommandRequest(CommandKind Kind, CommandPurpose Purpose, string ScopeId, string ResourceId);

internal sealed record CommandGrant(string ManagerId, EvidenceSnapshot Snapshot, CommandRequest Request,
    bool EvaluationReplay = false);

internal sealed class AccessPolicy
{
    internal EvidenceGrant? Authorize(AuthenticatedManager actor, EvidenceProjection projection, EvidenceRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.ScopeId) ||
            request.Measure is not null && (request.Resource != EvidenceResource.Metrics || request.Measure.Length > 100) ||
            ResolveAssignment(actor, projection) is not { } assignment)
        {
            return null;
        }

        var allows = (request.Resource, request.Purpose) switch
        {
            (EvidenceResource.Metrics or EvidenceResource.DecisionEffects, EvidencePurpose.MonitorPerformance) =>
                AllowsMetricScope(assignment, projection.Organization, request.ScopeId),
            (EvidenceResource.WorkloadTotals, EvidencePurpose.MonitorPerformance) =>
                assignment.Role != ManagementRole.SeniorManager &&
                AllowsMetricScope(assignment, projection.Organization, request.ScopeId),
            (EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows) =>
                assignment.Role == ManagementRole.SeniorManager && request.ScopeId == assignment.ScopeId,
            (EvidenceResource.Workload, EvidencePurpose.ManageWorkload) =>
                assignment.Role == ManagementRole.TeamSupervisor && request.ScopeId == assignment.ScopeId,
            (EvidenceResource.SalesTarget, EvidencePurpose.MonitorPerformance) =>
                assignment is { Role: ManagementRole.UnitManager, ScopeId: "U_SAL" } &&
                request.ScopeId == assignment.ScopeId,
            _ => false
        };

        return allows ? new(actor.Id, projection.Snapshot, request) : null;
    }

    internal ProductPageAccess DescribeProductPageAccess(AuthenticatedManager? actor, EvidenceProjection? projection)
    {
        if (actor is null)
        {
            return new("forbidden", [], null);
        }

        if (projection is null)
        {
            return new("unavailable", [], null);
        }

        if (DescribeDashboardAccess(actor, projection) is not { } dashboard)
        {
            return new("forbidden", [], null);
        }

        var canMonitorWorkflows = dashboard.ManagedScopeType == ManagedScopeType.Organization &&
            Authorize(actor, projection,
                new(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, dashboard.ScopeId)) is not null;
        return new("authorized", canMonitorWorkflows
            ? ["home", "dashboard", "assistant", "workflow-control"]
            : ["home", "dashboard", "assistant"], dashboard);
    }

    internal DashboardAccessContext? DescribeDashboardAccess(AuthenticatedManager actor, EvidenceProjection projection)
    {
        var assignment = ResolveAssignment(actor, projection);
        if (assignment is null)
        {
            return null;
        }

        var org = projection.Organization;
        if (!OrganizationHierarchy.HasValidLevels(org))
        {
            return null;
        }
        var visible = org.Units.Select(unit => new DashboardScope(unit.Id, unit.ParentId))
            .Concat(org.Teams.Select(team => new DashboardScope(team.Id, team.UnitId)))
            .Where(scope => AllowsMetricScope(assignment, org, scope.Id))
            .OrderBy(scope => scope.Id, StringComparer.Ordinal)
            .ToArray();
        var visibleIds = visible.Select(scope => scope.Id).ToHashSet(StringComparer.Ordinal);
        var hierarchy = visible.Select(scope =>
            scope.ParentId is not null && !visibleIds.Contains(scope.ParentId) ? scope with { ParentId = null } : scope)
            .ToArray();
        var nodes = OrganizationHierarchy.Nodes(org).Where(node => visibleIds.Contains(node.Id))
            .Select(node => node.ParentId is not null && !visibleIds.Contains(node.ParentId)
                ? node with { ParentId = null } : node).ToArray();
        var managed = nodes.Single(node => node.Id == assignment.ScopeId);
        var visibleLevels = nodes.Select(node => node.LevelId).ToHashSet(StringComparer.Ordinal);
        var levelView = new DashboardHierarchyView(managed.LevelId, managed.PresentationClassification,
            OrganizationHierarchy.Levels(org).Where(level => visibleLevels.Contains(level.Id))
                .OrderBy(level => level.Order).ToArray(), nodes);
        // Parent-child metadata is recursive, but the current evaluation grant matrix stays unchanged.
        return new(assignment.Role, assignment.ManagedScopeType, assignment.ScopeId, projection.Snapshot, hierarchy)
        {
            OrganizationHierarchy = levelView
        };
    }

    // The organization-wide workflow grant covers aggregate stage evidence, not the
    // individual metric/workload resources of the teams that own those stages.
    internal IReadOnlySet<string> DescribeWorkflowAggregateScopes(AuthenticatedManager actor,
        EvidenceProjection projection, string root)
    {
        if (Authorize(actor, projection, new(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, root)) is null ||
            !OrganizationHierarchy.HasValidLevels(projection.Organization))
            return new HashSet<string>(StringComparer.Ordinal);

        var parents = projection.Organization.Units.Select(unit => (unit.Id, Parent: unit.ParentId))
            .Concat(projection.Organization.Teams.Select(team => (team.Id, Parent: (string?)team.UnitId)))
            .ToDictionary(item => item.Id, item => item.Parent, StringComparer.Ordinal);
        bool DescendsFromRoot(string id)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = id;
            while (cursor is not null && parents.TryGetValue(cursor, out var parent) && visited.Add(cursor))
            {
                if (cursor == root) return parent is null;
                cursor = parent;
            }
            return false;
        }
        return parents.Keys.Where(DescendsFromRoot).ToHashSet(StringComparer.Ordinal);
    }

    internal EvidenceGrant? AuthorizeReport(AuthenticatedManager actor, EvidenceProjection projection, string scopeId)
    {
        return ResolveAssignment(actor, projection)?.ScopeId == scopeId
            ? new(actor.Id, projection.Snapshot, new(EvidenceResource.ReportPackage, EvidencePurpose.MonitorPerformance, scopeId))
            : null;
    }

    internal IReadOnlyList<(OrganizationHierarchyNode Node, EvidenceGrant Grant)> AuthorizeHomeHealth(
        AuthenticatedManager actor, EvidenceProjection current, EvidenceProjection pinned, string managedScope)
    {
        if (ResolveAssignment(actor, current) is not { } assignment || assignment.ScopeId != managedScope ||
            ResolveAssignment(actor, pinned) != assignment || !OrganizationHierarchy.HasValidLevels(current.Organization) ||
            !OrganizationHierarchy.HasValidLevels(pinned.Organization))
        {
            return [];
        }

        var currentIds = Subtree(OrganizationHierarchy.Nodes(current.Organization), managedScope)
            .Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        return Subtree(OrganizationHierarchy.Nodes(pinned.Organization).Where(node => currentIds.Contains(node.Id)),
                managedScope)
            .Select(node => (node, new EvidenceGrant(actor.Id, pinned.Snapshot,
                new(EvidenceResource.HomeHealth, EvidencePurpose.MonitorPerformance, node.Id))))
            .ToArray();
    }

    private static IEnumerable<OrganizationHierarchyNode> Subtree(IEnumerable<OrganizationHierarchyNode> nodes,
        string root)
    {
        var byParent = nodes.ToLookup(node => node.Id == root ? null : node.ParentId, StringComparer.Ordinal);
        var pending = new Queue<OrganizationHierarchyNode>();
        pending.Enqueue(byParent[null].Single(node => node.Id == root) with { ParentId = null });
        while (pending.TryDequeue(out var node))
        {
            yield return node;
            foreach (var child in byParent[node.Id])
            {
                pending.Enqueue(child);
            }
        }
    }

    internal EvidenceGrant? AuthorizeArchive(AuthenticatedManager actor, EvidenceProjection projection)
    {
        return ResolveAssignment(actor, projection) is { Role: ManagementRole.SeniorManager } assignment
            ? new(actor.Id, projection.Snapshot, new(EvidenceResource.ArchiveReference,
                EvidencePurpose.MonitorPerformance, assignment.ScopeId))
            : null;
    }

    internal CommandGrant? AuthorizeCommand(AuthenticatedManager actor, EvidenceProjection projection,
        CommandRequest request) => AuthorizeCommand(actor, projection, request, evaluationReplay: false);

    internal CommandGrant? AuthorizeEvaluationCommand(AuthenticatedManager actor, EvidenceProjection projection,
        CommandRequest request) => AuthorizeCommand(actor, projection, request, evaluationReplay: true);

    private static CommandGrant? AuthorizeCommand(AuthenticatedManager actor, EvidenceProjection projection,
        CommandRequest request, bool evaluationReplay)
    {
        if (string.IsNullOrWhiteSpace(request.ScopeId) || string.IsNullOrWhiteSpace(request.ResourceId) ||
            request.ResourceId.Length > 100 || projection.Snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            ResolveAssignment(actor, projection) is not { } assignment)
        {
            return null;
        }

        var org = projection.Organization;
        var allows = (request.Kind, request.Purpose) switch
        {
            (CommandKind.ManagerPriority, CommandPurpose.ConfigureManagement) =>
                request.ScopeId == assignment.ScopeId && request.ResourceId == actor.Id,
            (CommandKind.OrganizationRevision, CommandPurpose.ConfigureManagement) =>
                assignment.Role == ManagementRole.SeniorManager && request.ScopeId == assignment.ScopeId &&
                request.ResourceId == assignment.ScopeId,
            (CommandKind.KpiThreshold, CommandPurpose.ConfigureManagement) =>
                evaluationReplay
                    ? assignment.Role is ManagementRole.UnitManager or ManagementRole.SeniorManager &&
                        AllowsMetricScope(assignment, org, request.ScopeId)
                    : AllowsOperationalConfigurationScope(assignment, org, request.ScopeId),
            _ => false
        };

        return allows ? new(actor.Id, projection.Snapshot, request, evaluationReplay) : null;
    }

    // Operational configuration authority does not enlarge any evidence-read projection.
    // Senior management can address every existing entity, including the organization itself;
    // subordinate managers remain within their current authorized metric scope.
    private static bool AllowsOperationalConfigurationScope(ManagementAssignment assignment,
        OrganizationRevision organization, string scopeId) =>
        assignment.Role == ManagementRole.SeniorManager
            ? organization.Units.Any(unit => unit.Id == scopeId) ||
                organization.Teams.Any(team => team.Id == scopeId)
            : AllowsMetricScope(assignment, organization, scopeId);

    internal string? PersonalPriorityScope(AuthenticatedManager actor, OrganizationRevision organization) =>
        ResolveAssignment(actor, organization)?.ScopeId;

    internal bool CanConfigureOperationalScope(AuthenticatedManager actor, OrganizationRevision organization,
        string scopeId) => ResolveAssignment(actor, organization) is { } assignment &&
        AllowsOperationalConfigurationScope(assignment, organization, scopeId);

    internal bool CanManageConfiguration(AuthenticatedManager actor, OrganizationRevision organization) =>
        ResolveAssignment(actor, organization) is { Role: ManagementRole.SeniorManager };

    private static ManagementAssignment? ResolveAssignment(AuthenticatedManager actor, EvidenceProjection projection) =>
        projection.Snapshot.PolicyVersion == EvidenceProjectionVersion.Current
            ? ResolveAssignment(actor, projection.Organization)
            : null;

    private static ManagementAssignment? ResolveAssignment(AuthenticatedManager actor, OrganizationRevision org)
    {
        if (string.IsNullOrWhiteSpace(actor.Id))
        {
            return null;
        }
        var manager = org.Managers.SingleOrDefault(m => m.Id == actor.Id);
        if (manager is null || string.IsNullOrWhiteSpace(manager.ScopeId))
        {
            return null;
        }

        var unit = org.Units.SingleOrDefault(u => u.Id == manager.ScopeId && u.ManagerId == actor.Id);
        var team = org.Teams.SingleOrDefault(t => t.Id == manager.ScopeId && t.ManagerId == actor.Id);
        return (unit, team) switch
        {
            ({ Id: "ORG", ParentId: null }, null) =>
                new(ManagementRole.SeniorManager, ManagedScopeType.Organization, manager.ScopeId),
            ({ Id: not "ORG" }, null) => new(ManagementRole.UnitManager, ManagedScopeType.Unit, manager.ScopeId),
            (null, not null) => new(ManagementRole.TeamSupervisor, ManagedScopeType.Team, manager.ScopeId),
            _ => null
        };
    }

    private static bool AllowsMetricScope(ManagementAssignment assignment, OrganizationRevision org, string scopeId) =>
        scopeId == assignment.ScopeId || (assignment.Role switch
        {
            ManagementRole.SeniorManager => org.Units.Any(unit => unit.Id == scopeId && unit.ParentId == assignment.ScopeId),
            ManagementRole.UnitManager => org.Teams.Any(team => team.Id == scopeId && team.UnitId == assignment.ScopeId),
            _ => false
        });

    private sealed record ManagementAssignment(ManagementRole Role, ManagedScopeType ManagedScopeType, string ScopeId);
}
