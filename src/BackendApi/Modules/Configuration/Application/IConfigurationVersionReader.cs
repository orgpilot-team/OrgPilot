using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

public interface IConfigurationVersionReader
{
    Task<ActiveConfiguration> ResolveAsync(int businessDay, CancellationToken cancellationToken = default);
    Task<ConfigurationCandidate?> ReadCurrentOrganizationAsync(int? trustedBusinessDay,
        CancellationToken cancellationToken);
}
