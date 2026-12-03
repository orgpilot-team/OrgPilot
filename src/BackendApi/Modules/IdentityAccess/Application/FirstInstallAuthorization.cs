namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Called only after the account-administrator authentication policy has verified the session.
internal sealed class FirstInstallAuthorization(KeycloakAccountProvisioner provider)
{
    internal Task<bool> IsEligibleAsync(VerifiedLogin administrator, CancellationToken cancellationToken) =>
        provider.IsDeploymentAdministratorAsync(administrator, cancellationToken);
}
