using System.Text.Json;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Product configuration authority is not an evidence grant. Only a verified login and
// the current approved product organization can establish this capability. No snapshot,
// evaluation identity, caller-supplied role or fabricated calendar is consulted.
internal sealed class CurrentConfigurationAuthorization(IManagerIdentityResolver identities,
    IConfigurationVersionReader versions, AccessPolicy policy, AuditService audit)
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

    internal async Task<CurrentPriorityAccess?> ResolvePriorityAsync(VerifiedLogin? login, int businessDay,
        CancellationToken cancellationToken)
    {
        var actor = await identities.ResolveAsync(login, cancellationToken);
        var revision = actor is null ? null : await versions.ReadCurrentOrganizationAsync(businessDay, cancellationToken);
        var organization = revision is null ? null : JsonSerializer.Deserialize<OrganizationRevision>(revision.PayloadJson);
        if (actor is null || revision is null || organization is null ||
            policy.PersonalPriorityScope(actor, organization) is not { } scope)
        {
            return null;
        }

        return new(actor, revision.Id, organization, scope);
    }

    internal IConfigurationAuthority PriorityAuthorityFor(VerifiedLogin? login, int businessDay,
        string organizationVersion, string commandId) =>
        new PriorityAuthority(this, login, businessDay, organizationVersion, commandId);

    internal IConfigurationAuthority ThresholdAuthorityFor(VerifiedLogin? login, int businessDay,
        string organizationVersion, string scopeId, string kpiId, string commandId) =>
        new ThresholdAuthority(this, login, businessDay, organizationVersion, scopeId, kpiId, commandId);

    internal IConfigurationAuthority ManagementAuthorityFor(VerifiedLogin? login, int day, string organizationVersion,
        CandidateKind kind, string key, string commandId) =>
        new ManagementAuthority(this, login, day, organizationVersion, kind, key, commandId);

    internal async Task<CurrentPriorityAccess> RequireSeniorAsync(VerifiedLogin? login, int day,
        CancellationToken token)
    {
        var access = await ResolvePriorityAsync(login, day, token);
        if (access is null || !CanManageAdvanced(access))
        {
            throw new UnauthorizedAccessException("Current Senior Manager authority is required.");
        }
        return access;
    }

    private sealed class ManagementAuthority(CurrentConfigurationAuthorization authorization, VerifiedLogin? login,
        int day, string organizationVersion, CandidateKind allowedKind, string allowedKey, string commandId) : IConfigurationAuthority
    {
        public async Task DemandAsync(string actorId, CandidateKind kind, string key, CancellationToken token)
        {
            var access = await authorization.ResolvePriorityAsync(login, day, token);
            var allowed = access is not null && access.Actor.Id == actorId &&
                access.OrganizationVersion == organizationVersion &&
                authorization.CanManageAdvanced(access) && kind == allowedKind && key == allowedKey;
            await authorization._audit.RecordAsync(new(AuditEventKind.CommandDecision,
                access?.Actor.Id ?? "", "", access?.OrganizationVersion ?? "", EvidenceProjectionVersion.Current,
                "management-configuration", "configure-management", allowed ? key : "",
                allowed ? "authorized" : "refused_out_of_scope", "", commandId, null, null,
                AuditService.CurrentTraceId(), null), token);
            if (!allowed)
            {
                throw new UnauthorizedAccessException("Current Senior Manager authority is required.");
            }
        }
    }

    private bool CanManageAdvanced(CurrentPriorityAccess access) =>
        policy.CanManageConfiguration(access.Actor, access.Organization);

    private sealed class ThresholdAuthority(CurrentConfigurationAuthorization authorization, VerifiedLogin? login,
        int businessDay, string organizationVersion, string scopeId, string kpiId, string commandId) : IConfigurationAuthority
    {
        public async Task DemandAsync(string actorId, CandidateKind kind, string key, CancellationToken cancellationToken)
        {
            var access = await authorization.ResolvePriorityAsync(login, businessDay, cancellationToken);
            var allowed = access is not null && access.Actor.Id == actorId &&
                access.OrganizationVersion == organizationVersion && kind == CandidateKind.KpiDefinition &&
                key == kpiId && authorization.CanConfigureScope(access, scopeId);
            await authorization._audit.RecordAsync(new(AuditEventKind.CommandDecision,
                access?.Actor.Id ?? "", "", access?.OrganizationVersion ?? "", EvidenceProjectionVersion.Current,
                "operational-threshold", "configure-management", allowed ? scopeId : "",
                allowed ? "authorized" : "refused_out_of_scope", "", commandId, null, null,
                AuditService.CurrentTraceId(), null), cancellationToken);
            if (!allowed)
            {
                throw new UnauthorizedAccessException("Current scoped threshold authority is required.");
            }
        }
    }

    internal bool CanConfigureScope(CurrentPriorityAccess access, string scopeId) =>
        policy.CanConfigureOperationalScope(access.Actor, access.Organization, scopeId);

    private sealed class PriorityAuthority(CurrentConfigurationAuthorization authorization, VerifiedLogin? login,
        int businessDay, string organizationVersion, string commandId) : IConfigurationAuthority
    {
        public async Task DemandAsync(string actorId, CandidateKind kind, string key,
            CancellationToken cancellationToken)
        {
            var access = await authorization.ResolvePriorityAsync(login, businessDay, cancellationToken);
            var allowed = access is not null && access.Actor.Id == actorId &&
                access.OrganizationVersion == organizationVersion && kind == CandidateKind.ManagerPriority &&
                key == actorId;
            await authorization._audit.RecordAsync(new(AuditEventKind.CommandDecision,
                access?.Actor.Id ?? "", "", access?.OrganizationVersion ?? "", EvidenceProjectionVersion.Current,
                "manager-priority", "configure-management", allowed ? access!.ScopeId : "",
                allowed ? "authorized" : "refused_out_of_scope", "", commandId, null, null,
                AuditService.CurrentTraceId(), null), cancellationToken);
            if (!allowed)
            {
                throw new UnauthorizedAccessException("Current personal priority authority is required.");
            }
        }
    }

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

internal sealed record CurrentPriorityAccess(AuthenticatedManager Actor, string OrganizationVersion,
    OrganizationRevision Organization, string ScopeId);
