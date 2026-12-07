using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record EvidenceRead(Guid QueryId, string Outcome, IReadOnlyList<JsonElement> Rows);

internal sealed record EvidenceReadReceipt(Guid QueryId, string ManagerId, EvidenceSnapshot Snapshot,
    EvidenceRequest Request, string Outcome, string ResultHash, string TraceId, string? QuestionId = null,
    string? ValidatedSql = null, string? AgentJobId = null, int? AgentAttemptNumber = null);

internal interface IScopedQueryPort
{
    Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken);
    Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken);
}

internal sealed class ScopedEvidenceService(IManagerIdentityResolver identities, AccessPolicy policy, IScopedQueryPort query,
    AuditService auditService)
{
    internal async Task<EvidenceRead> ReadAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        EvidenceRequest request, CancellationToken cancellationToken) =>
        await ReadForActorAsync(await identities.ResolveAsync(login, cancellationToken), snapshot, request,
            cancellationToken);

    internal async Task<EvidenceRead> ReadForActorAsync(AuthenticatedManager? actor, EvidenceSnapshot snapshot,
        EvidenceRequest request, CancellationToken cancellationToken, AgentJobFence? fence = null)
    {
        using var audit = new Activity("evidence.read-receipt").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();
        var outcome = "refused_out_of_scope";
        var recordedScopeId = "";
        IReadOnlyList<JsonElement> rows = [];
        if (actor is not null && snapshot.PolicyVersion == EvidenceProjectionVersion.Current)
        {
            var projection = await query.ReadProjectionAsync(snapshot.Id, cancellationToken);
            if (projection is null)
            {
                outcome = "data_unavailable";
            }
            else if (projection.Snapshot == snapshot)
            {
                if (projection.Organization.Units.Any(unit => unit.Id == request.ScopeId) ||
                    projection.Organization.Teams.Any(team => team.Id == request.ScopeId))
                {
                    recordedScopeId = request.ScopeId;
                }

                if (policy.Authorize(actor, projection, request) is { } grant)
                {
                    rows = await query.ReadAsync(grant, cancellationToken);
                    outcome = rows.Count == 0 ? "data_unavailable" : "available";
                }
            }
        }

        var recordedRequest = request with
        {
            ScopeId = recordedScopeId,
            Measure = rows.Count > 0 ? request.Measure : null
        };
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
        await query.RecordAsync(new(id, actor?.Id ?? "", snapshot, recordedRequest, outcome, hash,
            audit.TraceId.ToHexString(), AgentJobId: fence?.JobId, AgentAttemptNumber: fence?.AttemptNumber),
            cancellationToken);
        await auditService.RecordAsync(new(AuditEventKind.EvidenceRead, actor?.Id ?? "", snapshot.Id,
            snapshot.OrganizationVersion, snapshot.PolicyVersion, ResourceName(request.Resource),
            PurposeName(request.Purpose), recordedRequest.ScopeId, outcome, hash, null, null, null,
            audit.TraceId.ToHexString(), null), cancellationToken);
        return new(id, outcome, rows);
    }

    private static string ResourceName(EvidenceResource resource) => resource switch
    {
        EvidenceResource.Metrics => "metrics",
        EvidenceResource.Workflow => "workflow",
        EvidenceResource.Workload => "workload",
        EvidenceResource.WorkloadTotals => "workload-totals",
        EvidenceResource.SalesTarget => "sales-target",
        EvidenceResource.ReportPackage => "report-package",
        _ => "unknown"
    };

    private static string PurposeName(EvidencePurpose purpose) => purpose switch
    {
        EvidencePurpose.MonitorPerformance => "monitor-performance",
        EvidencePurpose.MonitorWorkflows => "monitor-workflows",
        EvidencePurpose.ManageWorkload => "manage-workload",
        _ => "unknown"
    };
}
