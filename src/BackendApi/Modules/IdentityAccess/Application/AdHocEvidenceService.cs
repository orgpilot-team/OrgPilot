using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal interface IAdHocEvidenceQueryPort : IScopedQueryPort
{
    Task<IReadOnlyList<JsonElement>> ReadAdHocAsync(EvidenceGrant grant, AdHocEvidenceQuery statement,
        CancellationToken cancellationToken);
}

internal sealed class AdHocEvidenceService(IManagerIdentityResolver identities, AccessPolicy policy,
    IAdHocEvidenceQueryPort query, AuditService auditService)
{
    internal async Task<EvidenceRead> ReadAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        EvidenceRequest request, string questionId, string sql, CancellationToken cancellationToken) =>
        await ReadForActorAsync(await identities.ResolveAsync(login, cancellationToken), snapshot, request,
            questionId, sql, cancellationToken);

    internal async Task<EvidenceRead> ReadForActorAsync(AuthenticatedManager? actor, EvidenceSnapshot snapshot,
        EvidenceRequest request, string questionId, string sql, CancellationToken cancellationToken,
        AgentJobFence? fence = null)
    {
        using var audit = new Activity("evidence.ad-hoc-read").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();
        if (actor is null || snapshot.PolicyVersion != EvidenceProjectionVersion.Current)
        {
            return new(id, "refused_out_of_scope", []);
        }

        var projection = await query.ReadProjectionAsync(snapshot.Id, cancellationToken);
        if (projection is null)
        {
            return new(id, "data_unavailable", []);
        }

        if (projection.Snapshot != snapshot || policy.Authorize(actor, projection, request) is not { } grant)
        {
            return new(id, "refused_out_of_scope", []);
        }

        if (string.IsNullOrWhiteSpace(questionId) || questionId.Length > 200 || request.Measure is not null ||
            AdHocEvidenceQuery.Parse(sql, request.Resource) is not { } statement)
        {
            throw new InvalidDataException("The ad-hoc query does not match an approved read specification.");
        }

        var rows = await query.ReadAdHocAsync(grant, statement, cancellationToken);
        var outcome = rows.Count == 0 ? "data_unavailable" : "available";
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
        await query.RecordAsync(new(id, actor.Id, snapshot, request, outcome, hash, audit.TraceId.ToHexString(),
            questionId, sql, fence?.JobId, fence?.AttemptNumber), cancellationToken);
        await auditService.RecordAsync(new(AuditEventKind.EvidenceRead, actor.Id, snapshot.Id,
            snapshot.OrganizationVersion, snapshot.PolicyVersion, "ad-hoc", "monitor-performance", request.ScopeId,
            outcome, hash, null, questionId, sql, audit.TraceId.ToHexString(), null), cancellationToken);
        return new(id, outcome, rows);
    }
}
