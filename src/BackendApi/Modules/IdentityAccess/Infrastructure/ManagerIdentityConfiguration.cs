namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal static class ManagerIdentityConfiguration
{
    internal static ManagerIdentityResolver Bind(IConfiguration configuration) =>
        new(configuration.GetSection("ManagerIdentity:Bindings").Get<ManagerIdentityBinding[]>() ?? []);
}
