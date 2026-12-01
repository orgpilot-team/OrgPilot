using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

// Scripted replay commands are product commands. They pass the same AccessPolicy boundary as an
// interactive manager request; the scripted grant only narrows which actor may issue which command.
internal sealed class ScriptedConfiguration(IConfigurationStore store, ConfigurationValidator validator,
    ReplayOrganization organization, EligibleWarningReader warnings, CommandAuthorizationService commands)
{
    public async Task<IReadOnlyList<ReplayInputReceipt>> ApplyAsync(EvaluationInputs inputs, int day,
        ActiveConfiguration active, CancellationToken cancellationToken)
    {
        var receipts = new List<ReplayInputReceipt>();
        foreach (var entry in inputs.Events.Where(entry => entry.Day == day).OrderBy(entry => entry.Position))
        {
            var grant = inputs.CommandProfile?.Grants.SingleOrDefault(grant => grant.InputId == entry.Id);
            if (entry.Kind is not ("priority" or "threshold_change" or "org_change"))
            {
                receipts.Add(new(entry.Id, entry.Position, entry.Kind, "deferred", null));
                continue;
            }

            if (grant is null)
            {
                receipts.Add(new(entry.Id, entry.Position, entry.Kind, "awaiting-grant", null));
                continue;
            }

            var org = await organization.ResolveAsync(inputs.Sources, active, Math.Max(1, day - 1), cancellationToken);
            var manager = org.Managers.SingleOrDefault(manager => manager.Id == entry.ManagerId);
            if (grant.Actor != entry.ManagerId || grant.Day != day || grant.Kind != entry.Kind ||
                manager is null || manager.ScopeId != grant.Scope)
            {
                throw new UnauthorizedAccessException("The scripted grant does not match the active replay principal.");
            }

            var request = CommandRequestFor(grant, org)
                ?? throw new UnauthorizedAccessException("The scripted operation is outside the provisional grant.");
            var organizationVersion = ConfigurationVersionReader.References(active).OrganizationRevisionId
                ?? inputs.Sources.OrganizationHash();
            var snapshot = new EvidenceSnapshot($"replay:{inputs.Calendar.ReplayId}:day:{day}",
                organizationVersion, EvidenceProjectionVersion.Current);
            var projection = new EvidenceProjection(snapshot, org);
            var decision = await commands.AuthorizePinnedReplayAsync(new AuthenticatedManager(manager.Id), projection,
                request, $"replay:{inputs.Calendar.ReplayId}:{entry.Id}", cancellationToken);
            if (decision.Grant is not { } authorized)
            {
                throw new UnauthorizedAccessException("The scripted command was refused by the access policy.");
            }

            var candidate = await ApplyAsync(inputs, entry, authorized, org, cancellationToken);
            receipts.Add(new(entry.Id, entry.Position, entry.Kind, "applied", candidate.Id));
        }

        return receipts;
    }

    private static CommandRequest? CommandRequestFor(ReplayCommandGrant grant, OrganizationRevision org)
    {
        const CommandPurpose purpose = CommandPurpose.ConfigureManagement;
        return grant.Kind switch
        {
            "priority" when grant.OrderedKpis is { Length: > 0 } =>
                new(CommandKind.ManagerPriority, purpose, grant.Scope, grant.Actor),
            "threshold_change" when grant.Warning is { } warning && ReplayOrganization.Covers(org, grant.Scope, warning.EntityId) =>
                new(CommandKind.KpiThreshold, purpose, grant.Scope, warning.KpiId),
            "org_change" when grant.Scope == "ORG" && grant.Organization is { } change &&
                org.Units.Any(unit => unit.Id == change.Unit) =>
                new(CommandKind.OrganizationRevision, purpose, grant.Scope, grant.Scope),
            _ => null
        };
    }

    private async Task<ConfigurationCandidate> ApplyAsync(EvaluationInputs inputs, ScriptedInput entry,
        CommandGrant grant, OrganizationRevision org, CancellationToken cancellationToken)
    {
        var commandId = $"replay:{inputs.Calendar.ReplayId}:{entry.Id}";
        return grant.Request.Kind switch
        {
            CommandKind.ManagerPriority when entry.Kind == "priority" =>
                await SubmitAsync(CandidateKind.ManagerPriority, grant.ManagerId,
                    new ManagerPriority(grant.ManagerId, inputs.CommandProfile!.Grants
                        .Single(grantEntry => grantEntry.InputId == entry.Id).OrderedKpis!)),
            CommandKind.KpiThreshold when entry.Kind == "threshold_change" =>
                await SubmitAsync(CandidateKind.KpiDefinition, grant.Request.ResourceId,
                    await warnings.ReadAsync(inputs.Sources.KpiDictionary.Sha256,
                        inputs.CommandProfile!.Grants.Single(grantEntry => grantEntry.InputId == entry.Id).Warning!,
                        cancellationToken)),
            CommandKind.OrganizationRevision when entry.Kind == "org_change" =>
                await SubmitAsync(CandidateKind.Organization, "ORG",
                    AddTeam(org, inputs.CommandProfile!.Grants.Single(grantEntry => grantEntry.InputId == entry.Id)
                        .Organization!)),
            _ => throw new UnauthorizedAccessException("The scripted operation is outside the provisional grant.")
        };

        async Task<ConfigurationCandidate> SubmitAsync<T>(CandidateKind kind, string key, T payload)
        {
            var service = new ConfigurationService(store, CommandAuthorizationService.AuthorityFor(grant), validator);
            var candidate = await service.SubmitAsync(kind, key, entry.Day, grant.ManagerId, commandId, payload,
                cancellationToken);
            await service.ApproveAsync(candidate.Id, grant.ManagerId, entry.Day, cancellationToken);
            return candidate;
        }
    }

    private static OrganizationRevision AddTeam(OrganizationRevision org, ReplayOrganizationChange change) =>
        new(org.Units, org.Teams.Append(new(change.Team, change.Unit, change.Manager)).ToArray(),
            org.Managers.Append(new(change.Manager, change.Team)).ToArray(),
            org.Staff.Concat(change.Staff.Select(id => new OrganizationStaff(id, change.Team))).ToArray());
}
