using System.Text.Json;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

public interface IConfigurationStore
{
    Task<string> SaveCandidateAsync(ConfigurationCandidate candidate, CancellationToken cancellationToken);
    Task<ConfigurationCandidate> ReadCandidateAsync(string id, CancellationToken cancellationToken);
    Task SaveApprovalAsync(ConfigurationApproval approval, CancellationToken cancellationToken);
    Task<ActiveConfiguration> ReadActiveAsync(int businessDay, CancellationToken cancellationToken);
}

public sealed class ConfigurationService(IConfigurationStore store, IConfigurationAuthority authority,
    ConfigurationValidator validator)
{
    public Task<ConfigurationCandidate> SubmitAsync<T>(CandidateKind kind, string key, int businessDay,
        string actorId, string commandId, T payload, CancellationToken cancellationToken = default) =>
        SubmitCoreAsync(kind, key, businessDay, actorId, commandId, payload, false, cancellationToken);

    internal Task<ConfigurationCandidate> SubmitValidatedAsync<T>(CandidateKind kind, string key, int businessDay,
        string actorId, string commandId, T payload, CancellationToken cancellationToken) =>
        SubmitCoreAsync(kind, key, businessDay, actorId, commandId, payload, true, cancellationToken);

    private async Task<ConfigurationCandidate> SubmitCoreAsync<T>(CandidateKind kind, string key, int businessDay,
        string actorId, string commandId, T payload, bool validateBeforeSave, CancellationToken cancellationToken)
    {
        if (businessDay < 1 || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(commandId) ||
            commandId == FirstInstallPlan.CommandId)
        {
            throw new ArgumentException("An explicit command identity, key and business day are required.");
        }

        await authority.DemandAsync(actorId, kind, key, cancellationToken);
        var candidate = new ConfigurationCandidate("", kind, key, businessDay,
            kind == CandidateKind.SharedVisualization ? businessDay : checked(businessDay + 1),
            actorId, commandId, JsonSerializer.Serialize(payload));
        candidate = candidate with
        {
            Id = ConfigurationFingerprint.Of(candidate)
        };
        if (validateBeforeSave)
        {
            await validator.ValidateAsync(candidate, cancellationToken);
        }

        var existingId = await store.SaveCandidateAsync(candidate, cancellationToken);
        if (existingId != candidate.Id)
        {
            throw new InvalidOperationException("Command identity reused with different payload.");
        }

        return candidate;
    }

    public async Task ApproveAsync(string candidateId, string actorId, int businessDay,
        CancellationToken cancellationToken = default)
    {
        var candidate = await store.ReadCandidateAsync(candidateId, cancellationToken);
        if (candidate.CommandId == FirstInstallPlan.CommandId || businessDay < 1)
        {
            throw new InvalidOperationException("The initial organization can only be activated by completed first-install provisioning.");
        }

        if (candidate.ActorId != actorId)
        {
            throw new UnauthorizedAccessException("Only the submitting manager can confirm this configuration candidate.");
        }

        await authority.DemandAsync(actorId, candidate.Kind, candidate.Key, cancellationToken);
        if (businessDay != candidate.SubmittedDay)
        {
            throw new InvalidOperationException("Late approval cannot retroactively activate a candidate; submit a new version.");
        }

        var validation = await validator.ValidateAsync(candidate, cancellationToken);
        await store.SaveApprovalAsync(new(candidateId, actorId, businessDay, validation), cancellationToken);
    }

    public Task<ActiveConfiguration> ResolveAsync(int businessDay, CancellationToken cancellationToken = default) =>
        store.ReadActiveAsync(businessDay, cancellationToken);

}
