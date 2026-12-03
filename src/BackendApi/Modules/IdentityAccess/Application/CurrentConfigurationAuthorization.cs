using System.Text.Json;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Product configuration authority is not an evidence grant. Only a verified login and
// the current approved product organization can establish this capability. No snapshot,
// evaluation identity, caller-supplied role or fabricated calendar is consulted.
internal sealed class CurrentConfigurationAuthorization(IManagerIdentityResolver identities,
    ConfigurationVersionReader versions, AccessPolicy policy, AuditService audit)
{
    private readonly AuditService _audit = audit;

    internal async Task<bool> CanManageAsync(VerifiedLogin? login, int? trustedBusinessDay,
        CancellationToken cancellationToken) =>
        await ResolveAsync(login, trustedBusinessDay, cancellationToken) is not null;

    // The product application must supply a server-trusted business ordinal and retain the
    // explicit confirmation workflow. Do not bind this authority to a browser-supplied day.
    // KPI registration and scoped Assistant operations require their own approved contracts.
    internal IConfigurationAuthority OrganizationAuthorityFor(VerifiedLogin login, int trustedBusinessDay) =>
        new OrganizationAuthority(this, login, trustedBusinessDay);

    private async Task<(AuthenticatedManager Actor, ConfigurationCandidate Revision)?> ResolveAsync(
        VerifiedLogin? login, int? trustedBusinessDay, CancellationToken cancellationToken)
    {
        var actor = await identities.ResolveAsync(login, cancellationToken);
        if (actor is null)
        {
            return null;
        }

        var revision = await versions.ReadCurrentOrganizationAsync(trustedBusinessDay, cancellationToken);
        if (revision is null)
        {
            return null;
        }

        var organization = JsonSerializer.Deserialize<OrganizationRevision>(revision.PayloadJson)
            ?? throw new InvalidDataException("Invalid approved product organization.");
        return policy.CanManageConfiguration(actor, organization) ? (actor, revision) : null;
    }

    private sealed class OrganizationAuthority(CurrentConfigurationAuthorization authorization, VerifiedLogin login,
        int trustedBusinessDay) : IConfigurationAuthority
    {
        public async Task DemandAsync(string actorId, CandidateKind kind, string key,
            CancellationToken cancellationToken)
        {
            var access = await authorization.ResolveAsync(login, trustedBusinessDay, cancellationToken);
            var allowed = access is { } grant && grant.Actor.Id == actorId &&
                kind == CandidateKind.Organization && key == FirstInstallPlan.RootId;
            // The audit record deliberately has no analytical snapshot reference. The
            // organization revision and policy version identify the configuration decision.
            await authorization._audit.RecordAsync(new(AuditEventKind.CommandDecision,
                allowed ? actorId : "", "", allowed ? access!.Value.Revision.Id : "",
                EvidenceProjectionVersion.Current, "configuration", "configure-management",
                allowed ? key : "", allowed ? "authorized" : "refused_out_of_scope", "",
                null, null, null, AuditService.CurrentTraceId(), null), cancellationToken);
            if (!allowed)
            {
                throw new UnauthorizedAccessException("Current product configuration authority is required.");
            }
        }
    }
}
