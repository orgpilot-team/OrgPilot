using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

// Preserve the existing scoped configuration context and isolation boundary.
// The application owns authorization and revalidation; the adapter owns EF and SQL.
internal interface IProductConfigurationTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}

internal sealed record CertifiedRegistrationOption(string DefinitionId, string KpiId, string Scope, string Receipt);

internal interface IProductConfigurationPersistence
{
    Task<IProductConfigurationTransaction> BeginConfirmationAsync(CancellationToken cancellationToken);
    Task<IProductConfigurationTransaction> BeginConsistentReadAsync(CancellationToken cancellationToken);
    Task<bool> OwnsCandidateAsync(string id, string actorId, CandidateKind kind, string commandPrefix,
        string? key, CancellationToken cancellationToken);
    Task<IReadOnlyList<CertifiedRegistrationOption>> ReadCertifiedOptionsAsync(string[] scopes,
        string[] registered, string? after, int limit, CancellationToken cancellationToken);
}
