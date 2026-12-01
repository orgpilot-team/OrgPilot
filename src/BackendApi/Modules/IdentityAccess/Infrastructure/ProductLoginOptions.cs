namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record ProductLoginOptions(string Issuer, string ClientId, string ClientSecret,
    string ProvisioningClientId, string ProvisioningClientSecret, Uri UsersUri, CookieSecurePolicy CookieSecurity)
{
    internal static ProductLoginOptions Read(IConfiguration configuration, bool development)
    {
        var issuer = configuration["Issuer"];
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var authority) || !string.IsNullOrEmpty(authority.UserInfo) ||
            !string.IsNullOrEmpty(authority.Query) || !string.IsNullOrEmpty(authority.Fragment) ||
            issuer!.EndsWith('/') || authority.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
                is not ["realms", var realm] ||
            (authority.Scheme != Uri.UriSchemeHttps && !(development && authority.IsLoopback && authority.Scheme == "http")))
        {
            throw new InvalidOperationException("ProductLogin:Issuer must identify an HTTPS Keycloak realm, or a loopback realm in development.");
        }

        var origin = authority.GetLeftPart(UriPartial.Authority);
        return new(issuer, Required("ClientId"), Required("ClientSecret"), Required("ProvisioningClientId"),
            Required("ProvisioningClientSecret"), new Uri($"{origin}/admin/realms/{realm}/users"),
            authority.Scheme == Uri.UriSchemeHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest);

        string Required(string key) => string.IsNullOrWhiteSpace(configuration[key])
            ? throw new InvalidOperationException($"ProductLogin:{key} is required when product login is enabled.")
            : configuration[key]!;
    }
}
