using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// The identity resolver maps a verified login to this product identity before the policy reads the organization.
internal sealed record AuthenticatedManager(string Id);

internal sealed record EvidenceSnapshot(string Id, string OrganizationVersion, string PolicyVersion);

internal enum EvidenceResource { Metrics, Workflow, Workload, WorkloadTotals, SalesTarget }

internal enum EvidencePurpose { MonitorPerformance, MonitorWorkflows, ManageWorkload }

internal sealed record EvidenceRequest(EvidenceResource Resource, EvidencePurpose Purpose, string ScopeId,
    string? Measure = null);

internal sealed record EvidenceProjection(EvidenceSnapshot Snapshot, OrganizationRevision Organization);

internal sealed record EvidenceGrant(string ManagerId, EvidenceSnapshot Snapshot, EvidenceRequest Request);

internal sealed class AccessPolicy
{
    internal EvidenceGrant? Authorize(AuthenticatedManager actor, EvidenceProjection projection, EvidenceRequest request)
    {
        if (string.IsNullOrWhiteSpace(actor.Id) || string.IsNullOrWhiteSpace(request.ScopeId) ||
            projection.Snapshot.PolicyVersion != EvidenceProjectionVersion.Current ||
            request.Measure is not null && (request.Resource != EvidenceResource.Metrics || request.Measure.Length > 100))
        {
            return null;
        }

        var org = projection.Organization;
        var manager = org.Managers.SingleOrDefault(m => m.Id == actor.Id);
        if (manager is null)
        {
            return null;
        }

        var unit = org.Units.SingleOrDefault(u => u.Id == manager.ScopeId && u.ManagerId == actor.Id);
        var team = org.Teams.SingleOrDefault(t => t.Id == manager.ScopeId && t.ManagerId == actor.Id);
        var senior = unit is { Id: "ORG", ParentId: null };
        var allows = (request.Resource, request.Purpose) switch
        {
            (EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance) when senior =>
                request.ScopeId == "ORG" || org.Units.Any(u => u.Id == request.ScopeId && u.ParentId == "ORG"),
            (EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance) when unit is not null =>
                request.ScopeId == unit.Id || org.Teams.Any(t => t.Id == request.ScopeId && t.UnitId == unit.Id),
            (EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance) => request.ScopeId == team?.Id,
            (EvidenceResource.WorkloadTotals, EvidencePurpose.MonitorPerformance) when !senior && unit is not null =>
                request.ScopeId == unit.Id || org.Teams.Any(t => t.Id == request.ScopeId && t.UnitId == unit.Id),
            (EvidenceResource.WorkloadTotals, EvidencePurpose.MonitorPerformance) => request.ScopeId == team?.Id,
            (EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows) => senior && request.ScopeId == "ORG",
            (EvidenceResource.Workload, EvidencePurpose.ManageWorkload) => request.ScopeId == team?.Id,
            (EvidenceResource.SalesTarget, EvidencePurpose.MonitorPerformance) =>
                unit?.Id == "U_SAL" && request.ScopeId == unit.Id,
            _ => false
        };

        return allows ? new(actor.Id, projection.Snapshot, request) : null;
    }
}
