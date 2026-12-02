namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record ProductLoginOptions(string Issuer, string ClientId, string ClientSecret,
    string ProvisioningClientId, string ProvisioningClientSecret, Uri UsersUri, CookieSecurePolicy CookieSecurity)
{
    internal Uri? FrontendOrigin { get; init; }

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
        var frontendOrigin = ReadFrontendOrigin(configuration["FrontendOrigin"], development);
        return new(issuer, Required("ClientId"), Required("ClientSecret"), Required("ProvisioningClientId"),
            Required("ProvisioningClientSecret"), new Uri($"{origin}/admin/realms/{realm}/users"),
            authority.Scheme == Uri.UriSchemeHttps ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest)
        {
            FrontendOrigin = frontendOrigin
        };

        string Required(string key) => string.IsNullOrWhiteSpace(configuration[key])
            ? throw new InvalidOperationException($"ProductLogin:{key} is required when product login is enabled.")
            : configuration[key]!;
    }

    private static Uri? ReadFrontendOrigin(string? value, bool development)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Uri.IsWellFormedUriString(value, UriKind.Absolute) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var origin) || origin.AbsolutePath != "/" ||
            origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0 ||
            (origin.Scheme != Uri.UriSchemeHttps && !(development && origin.IsLoopback && origin.Scheme == "http")))
        {
            throw new InvalidOperationException(
                "ProductLogin:FrontendOrigin must be an HTTPS origin or an HTTP loopback origin in development.");
        }

        return origin;
    }
}
