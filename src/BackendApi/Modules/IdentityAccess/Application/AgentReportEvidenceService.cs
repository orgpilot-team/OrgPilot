using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Internal Backend use case. Runtime supplies a lease fence and a reference, not a scope or actor.
// No route is exposed until the report graph is wired.
internal sealed class AgentReportEvidenceService(IAgentJobRepository jobs, ReportEvidenceService evidence)
{
    internal async Task<ReportEvidenceRead> ReadAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken)
    {
        var job = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (job is null || job.JobType is not ("AnalyzeSignal" or "WriteManagerReport")
            || job.Context.Resource != "report-package" || job.Context.Purpose != "monitor-performance"
            || job.Context.SnapshotId is not { } snapshotId
            || !job.Context.EvidenceRefs.Contains(reportId, StringComparer.Ordinal))
        {
            return Refused();
        }

        var context = job.Context;
        var snapshot = new EvidenceSnapshot(snapshotId, context.OrganizationVersion, context.PolicyVersion);
        // Existing report access policy and scoped query gateway reauthorize the pinned manager.
        var result = await evidence.ReadForActorAsync(new AuthenticatedManager(context.ActorId), snapshot,
            context.ScopeId, reportId, fence, cancellationToken);

        // A read started by a valid lease cannot be delivered by an expired/replaced attempt.
        return await jobs.ReadLeasedContextAsync(fence, cancellationToken) is not null ? result : Refused();
    }

    private static ReportEvidenceRead Refused() => new(Guid.NewGuid(), "refused_out_of_scope", null);
}
