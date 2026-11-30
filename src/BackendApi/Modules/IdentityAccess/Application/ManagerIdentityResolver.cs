namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// The caller supplies these values after verifying the login or establishing a trusted evaluation fixture.
internal sealed record VerifiedLogin(string Issuer, string Subject);

internal sealed record ManagerIdentityBinding(string Issuer, string Subject, string ManagerId);

internal interface IManagerIdentityResolver
{
    Task<AuthenticatedManager?> ResolveAsync(VerifiedLogin? login, CancellationToken cancellationToken);
}

internal sealed class ManagerIdentityResolver : IManagerIdentityResolver
{
    private readonly Dictionary<(string Issuer, string Subject), AuthenticatedManager> _managers = new();

    internal ManagerIdentityResolver(IEnumerable<ManagerIdentityBinding> bindings)
    {
        foreach (var binding in bindings)
        {
            if (string.IsNullOrWhiteSpace(binding.Issuer) || string.IsNullOrWhiteSpace(binding.Subject) ||
                string.IsNullOrWhiteSpace(binding.ManagerId))
            {
                throw new InvalidOperationException("Each manager identity binding requires an issuer, subject, and manager ID.");
            }

            if (!_managers.TryAdd((binding.Issuer, binding.Subject), new AuthenticatedManager(binding.ManagerId)))
            {
                throw new InvalidOperationException("Each issuer and subject pair must have exactly one manager binding.");
            }
        }
    }

    internal AuthenticatedManager? Resolve(VerifiedLogin? login) =>
        login is null ? null : _managers.GetValueOrDefault((login.Issuer, login.Subject));

    public Task<AuthenticatedManager?> ResolveAsync(VerifiedLogin? login, CancellationToken cancellationToken) =>
        Task.FromResult(Resolve(login));
}
