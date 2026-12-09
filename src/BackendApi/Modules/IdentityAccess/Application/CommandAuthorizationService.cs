using System.Diagnostics;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record CommandDecision(string Outcome, string TraceId, CommandGrant? Grant);

// Every manager and configuration command passes this boundary before the Configuration Service
// sees it. The single authority is AccessPolicy; there is no second, permissive path.
internal sealed class CommandAuthorizationService(IManagerIdentityResolver identities, AccessPolicy policy,
    ICommandReceiptPort receipts, AuditService auditService)
{
    internal async Task<CommandDecision> AuthorizeAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        CommandRequest request, string commandId, CancellationToken cancellationToken)
    {
        var actor = await identities.ResolveAsync(login, cancellationToken);
        EvidenceProjection? projection = null;
        if (actor is not null && snapshot.PolicyVersion == EvidenceProjectionVersion.Current)
        {
            projection = await receipts.ReadProjectionAsync(snapshot.Id, cancellationToken);
        }

        var grant = actor is not null && projection is not null && projection.Snapshot == snapshot
            ? policy.AuthorizeCommand(actor, projection, request)
            : null;
        return await RecordDecisionAsync(actor, snapshot, request, grant, commandId, cancellationToken);
    }

    internal Task<CommandDecision> AuthorizePinnedReplayAsync(AuthenticatedManager actor, EvidenceProjection projection,
        CommandRequest request, string commandId, CancellationToken cancellationToken) =>
        RecordDecisionAsync(actor, projection.Snapshot, request, policy.AuthorizeEvaluationCommand(actor, projection, request),
            commandId, cancellationToken);

    private async Task<CommandDecision> RecordDecisionAsync(AuthenticatedManager? actor, EvidenceSnapshot snapshot,
        CommandRequest request, CommandGrant? grant, string commandId, CancellationToken cancellationToken)
    {
        using var audit = new Activity("command.authorize").SetIdFormat(ActivityIdFormat.W3C).Start();
        var traceId = audit.TraceId.ToHexString();
        var outcome = grant is null ? "refused_out_of_scope" : "authorized";
        var recordedRequest = grant is null ? request with { ScopeId = "", ResourceId = "" } : request;
        await receipts.RecordCommandAsync(new(Guid.NewGuid(), actor?.Id ?? "", snapshot, recordedRequest, outcome, commandId,
            traceId), cancellationToken);
        await auditService.RecordAsync(new(AuditEventKind.CommandDecision, actor?.Id ?? "", snapshot.Id,
            snapshot.OrganizationVersion, snapshot.PolicyVersion, "configuration", "configure-management",
            recordedRequest.ScopeId, outcome, "", commandId, null, null, traceId,
            audit.Parent?.TraceId.ToHexString()), cancellationToken);
        return new(outcome, traceId, grant);
    }

    // The Configuration Service authority is derived from an already-authorized grant, so a caller
    // cannot widen a command by presenting a different actor, kind or resource.
    internal static IConfigurationAuthority AuthorityFor(CommandGrant grant) => new GrantedAuthority(grant);

    private sealed class GrantedAuthority(CommandGrant grant) : IConfigurationAuthority
    {
        public Task DemandAsync(string actorId, CandidateKind kind, string key, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var expected = grant.Request.Kind switch
            {
                CommandKind.ManagerPriority => CandidateKind.ManagerPriority,
                // The legacy Replay command selects an independently certified definition variant.
                // A product Target/Warn permission is not authority to replace a full KPI definition.
                // Keep it fail-closed until exact scoped payload/base-version validation is wired.
                CommandKind.KpiThreshold when grant.EvaluationReplay => CandidateKind.KpiDefinition,
                CommandKind.OrganizationRevision => CandidateKind.Organization,
                _ => throw new UnauthorizedAccessException("The command kind is not configurable.")
            };
            if (actorId != grant.ManagerId || kind != expected || key != grant.Request.ResourceId)
            {
                throw new UnauthorizedAccessException("The requested configuration command is outside the grant.");
            }

            return Task.CompletedTask;
        }
    }
}

internal sealed record CommandReceipt(Guid CommandRecordId, string ManagerId, EvidenceSnapshot Snapshot,
    CommandRequest Request, string Outcome, string CommandId, string TraceId);

internal interface ICommandReceiptPort
{
    Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken);
    Task RecordCommandAsync(CommandReceipt receipt, CancellationToken cancellationToken);
}
