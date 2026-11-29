using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed record KpiChange(string KpiId, string DefinitionVersion, string ParityReceiptId);

public sealed record ConfigurationCandidate(string Id, CandidateKind Kind, string Key,
    int SubmittedDay, int EffectiveDay, string ActorId, string CommandId, string PayloadJson) : IConfigurationVersionCandidate;
public sealed record ConfigurationApproval(string CandidateId, string ActorId, int ApprovedDay, string ValidationReference);
public sealed record ActiveConfiguration(string Version, int BusinessDay,
    IReadOnlyList<ConfigurationCandidate> Candidates);

public static class ConfigurationFingerprint
{
    public static string Of<T>(T value) => Convert.ToHexStringLower(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}

// The implementation must come from the trusted authorization boundary. No permissive
// default is registered; Stage 4 defines how replay supplies a trusted principal.
public interface IConfigurationAuthority
{
    Task DemandAsync(string actorId, CandidateKind kind, string key, CancellationToken cancellationToken);
}
