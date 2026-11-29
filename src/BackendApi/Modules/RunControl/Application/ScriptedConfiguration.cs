using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed class ScriptedConfiguration(IConfigurationStore store, ConfigurationValidator validator,
    ReplayOrganization organization, EligibleWarningReader warnings)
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

            var candidate = await ApplyAsync(inputs, entry, grant, org, cancellationToken);
            receipts.Add(new(entry.Id, entry.Position, entry.Kind, "applied", candidate.Id));
        }

        return receipts;
    }

    private async Task<ConfigurationCandidate> ApplyAsync(EvaluationInputs inputs, ScriptedInput entry,
        ReplayCommandGrant grant, OrganizationRevision org, CancellationToken cancellationToken)
    {
        var commandId = $"replay:{inputs.Calendar.ReplayId}:{entry.Id}";
        return grant.Kind switch
        {
            "priority" when grant.OrderedKpis is { Length: > 0 } kpis => await SubmitAsync(
                CandidateKind.ManagerPriority, grant.Actor, new ManagerPriority(grant.Actor, kpis)),
            "threshold_change" when grant.Warning is { } warning &&
                ReplayOrganization.Covers(org, grant.Scope, warning.EntityId) => await SubmitAsync(
                    CandidateKind.KpiDefinition, warning.KpiId,
                    await warnings.ReadAsync(inputs.Sources.KpiDictionary.Sha256, warning, cancellationToken)),
            "org_change" when grant.Scope == "ORG" && grant.Organization is { } change &&
                org.Units.Any(unit => unit.Id == change.Unit) => await SubmitAsync(
                    CandidateKind.Organization, "ORG", AddTeam(org, change)),
            _ => throw new UnauthorizedAccessException("The scripted operation is outside the provisional grant.")
        };

        async Task<ConfigurationCandidate> SubmitAsync<T>(CandidateKind kind, string key, T payload)
        {
            var service = new ConfigurationService(store, new EvaluationAuthority(grant.Actor, kind, key), validator);
            var candidate = await service.SubmitAsync(kind, key, entry.Day, grant.Actor, commandId, payload,
                cancellationToken);
            await service.ApproveAsync(candidate.Id, grant.Actor, entry.Day, cancellationToken);
            return candidate;
        }
    }

    private static OrganizationRevision AddTeam(OrganizationRevision org, ReplayOrganizationChange change) =>
        new(org.Units, org.Teams.Append(new(change.Team, change.Unit, change.Manager)).ToArray(),
            org.Managers.Append(new(change.Manager, change.Team)).ToArray(),
            org.Staff.Concat(change.Staff.Select(id => new OrganizationStaff(id, change.Team))).ToArray());

    private sealed class EvaluationAuthority(string actor, CandidateKind kind, string resource) : IConfigurationAuthority
    {
        public Task DemandAsync(string actorId, CandidateKind commandKind, string key, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (actorId != actor || commandKind != kind || key != resource)
            {
                throw new UnauthorizedAccessException("The requested configuration command is outside the replay grant.");
            }

            return Task.CompletedTask;
        }
    }
}
