using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Persistence;

// Internal application workflow. The caller must authenticate the deployment administrator,
// validate explicit confirmation and antiforgery, and supply the same immutable plan on retry.
// No provider call runs inside a database transaction and no credential is persisted.
internal sealed class FirstInstallProvisioning(FirstInstallStore store, KeycloakAccountProvisioner provider)
{
    internal async Task<bool> ResumeAsync(FirstInstallPlan plan, string temporaryPassword,
        CancellationToken cancellationToken)
    {
        if (!plan.IsValid() || temporaryPassword is null || temporaryPassword.Length is < 12 or > 128)
        {
            return false;
        }

        var state = await store.ReserveAsync(plan, cancellationToken);
        if (state is null)
        {
            return false;
        }

        if (state.Completed)
        {
            return true;
        }

        var account = await provider.PrepareFirstInstallAsync(plan.Username, state.ProviderMarker,
            state.ProviderSubject, temporaryPassword, cancellationToken);
        if (account is null || account.Login.Issuer != plan.Issuer ||
            account.Login.Subject == plan.AdministratorSubject ||
            state.ProviderSubject is null && account.Enabled)
        {
            return false;
        }

        if (!await store.BindAsync(plan, account.Login, cancellationToken))
        {
            return false;
        }

        // A retry after an ambiguous enable outcome reads the exact bound subject first.
        if (!account.Enabled)
        {
            await provider.EnableAsync(account.Login.Subject, cancellationToken);
        }

        var verified = await provider.ReadFirstInstallAsync(account.Login.Subject, plan.Username,
            state.ProviderMarker, cancellationToken);
        return verified is { Enabled: true } && verified.Login == account.Login &&
            await store.CompleteAsync(plan, verified.Login, cancellationToken);
    }
}
