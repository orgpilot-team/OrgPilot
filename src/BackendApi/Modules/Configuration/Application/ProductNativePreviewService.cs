using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record NativeSqlPreviewCommand(string ScopeId, string Sql, string ExpectedSnapshotId,
    DateOnly From, DateOnly Through);
internal sealed record NativeSqlPreviewView(string SnapshotId, string ScopeId, string Sql, DateOnly From, DateOnly Through,
    string Outcome, string ResultHash, NativePreviewPoint[] Points);

// An independent live-data check, not a parity receipt, not an activation,
// and never a raw fact read. Fresh installations without an authorized
// published projection retain synthetic grammar validation at registration.
internal sealed class ProductNativePreviewService(CurrentConfigurationAuthorization authorization,
    AccessPolicy policy, INativeKpiEvidencePort query, AuditService audit, IConfiguration configuration, TimeProvider time)
{
    internal async Task<NativeSqlPreviewView> PreviewAsync(VerifiedLogin? login, NativeSqlPreviewCommand request,
        CancellationToken token)
    {
        var day = ProductBusinessCalendar.Resolve(configuration, time).Day
            ?? throw new InvalidOperationException("Product calendar unavailable.");
        if (day<1)
        {
            throw new InvalidOperationException("Product calendar unavailable.");
        }
        var access = await authorization.RequireSeniorAsync(login, day, token);
        if (!NativeKpiSql.ValidId(request.ScopeId) || string.IsNullOrWhiteSpace(request.ExpectedSnapshotId) ||
            request.ExpectedSnapshotId.Length>128 || request.From>request.Through ||
            request.Through.DayNumber-request.From.DayNumber>30)
        {
            throw new ArgumentException("Exact snapshot, scope and a bounded date window are required.");
        }
        if (!authorization.CanConfigureScope(access, request.ScopeId))
        {
            throw new UnauthorizedAccessException("KPI scope is outside management authority.");
        }
        var plan = NativeKpiSql.Parse(request.Sql, request.ScopeId);
        var projection = await query.ReadLatestProjectionAsync(token);
        if (projection is null || projection.Snapshot.Id != request.ExpectedSnapshotId ||
            projection.Snapshot.OrganizationVersion != access.OrganizationVersion ||
            await query.ReadCutoffAsync(projection.Snapshot.Id, token) is not { } cutoff)
        {
            throw new InvalidOperationException("Current authorized projection is unavailable or changed.");
        }
        if (request.Through>cutoff)
        {
            throw new ArgumentException("Preview cannot extend beyond the pinned cutoff.");
        }
        var evidenceRequest = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, request.ScopeId);
        if (policy.Authorize(access.Actor, projection, evidenceRequest) is not { } grant)
        {
            throw new UnauthorizedAccessException("Management configuration does not grant additional analytical access.");
        }
        NativePreviewPoint[] points;
        string outcome;
        try
        {
            points = (await query.ReadNativePreviewAsync(grant, plan.Sql, request.From, request.Through, token)).ToArray();
            outcome = points.Length == 0?"data_unavailable":
                points.Length == request.Through.DayNumber-request.From.DayNumber+1 && points.All(p => p.Value is not null)
                    ?"available":"incomplete";
        }
        catch (NativePreviewTimeoutException) when (!token.IsCancellationRequested)
        {
            points = [];
            outcome = "preview_timeout";
        }
        var hash = AuditService.HashOf(new {projection.Snapshot.Id, request.ScopeId, plan.Sql, request.From, request.Through, points, outcome});
        await audit.RecordAsync(new(AuditEventKind.EvidenceRead, access.Actor.Id, projection.Snapshot.Id,
            access.OrganizationVersion, projection.Snapshot.PolicyVersion, "native-kpi-preview", "monitor-performance",
            request.ScopeId, outcome, hash, null, null, plan.Sql, AuditService.CurrentTraceId(), null), token);
        return new(projection.Snapshot.Id, request.ScopeId, plan.Sql, request.From, request.Through, outcome, hash, points);
    }
}
