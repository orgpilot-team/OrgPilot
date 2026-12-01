using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record EvidenceRead(Guid QueryId, string Outcome, IReadOnlyList<JsonElement> Rows);

internal sealed record EvidenceReadReceipt(Guid QueryId, string ManagerId, EvidenceSnapshot Snapshot,
    EvidenceRequest Request, string Outcome, string ResultHash, string TraceId, string? QuestionId = null,
    string? ValidatedSql = null);

internal interface IScopedQueryPort
{
    Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken);
    Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken);
}

internal sealed class ScopedEvidenceService(IManagerIdentityResolver identities, AccessPolicy policy, IScopedQueryPort query)
{
    internal async Task<EvidenceRead> ReadAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        EvidenceRequest request, CancellationToken cancellationToken)
    {
        using var audit = new Activity("evidence.read-receipt").SetIdFormat(ActivityIdFormat.W3C).Start();
        var actor = await identities.ResolveAsync(login, cancellationToken);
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
            audit.TraceId.ToHexString()), cancellationToken);
        return new(id, outcome, rows);
    }
}
