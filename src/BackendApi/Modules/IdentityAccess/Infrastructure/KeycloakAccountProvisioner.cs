using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record FirstInstallProviderAccount(VerifiedLogin Login, bool Enabled);

internal sealed record PreparedAccount(VerifiedLogin Login, bool Created);

internal sealed class KeycloakAccountProvisioner(HttpClient client, ProductLoginOptions options)
{
    internal async Task<PreparedAccount?> PrepareAsync(ProductLogin.CreateManagerAccount input,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, options.UsersUri)
        {
            Content = JsonContent.Create(new
            {
                username = input.Username,
                enabled = false,
                requiredActions = new[] { "UPDATE_PASSWORD" },
                credentials = new[] { new { type = "password", value = input.TemporaryPassword, temporary = true } }
            })
        };
        using var response = await SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            return await FindExistingAsync(input.Username, cancellationToken);
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.Created || response.Headers.Location is not { } createdAt ||
            !TryReadSubject(createdAt, out var subject))
        {
            throw new InvalidDataException("The identity provider did not return a created account reference.");
        }

        return new(new(options.Issuer, subject), true);
    }

    internal const string FirstInstallMarkerAttribute = "orgpilotFirstInstallMarker";
    internal const string FirstInstallAdministratorAttribute = "orgpilotFirstInstallAdministrator";

    // A verified session role alone is insufficient: this exact provider subject must be
    // the deployment-provisioned administrator, with an administrator-only marker.
    internal async Task<bool> IsDeploymentAdministratorAsync(VerifiedLogin login, CancellationToken cancellationToken)
    {
        if (login.Issuer != options.Issuer || string.IsNullOrWhiteSpace(login.Subject) ||
            login.Subject.Length > 255 ||
            !await HasProtectedAttributeAsync(FirstInstallAdministratorAttribute, cancellationToken))
        {
            return false;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{options.UsersUri}/{Uri.EscapeDataString(login.Subject)}");
        using var response = await SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        var account = await response.Content.ReadFromJsonAsync<MarkedProviderAccount>(cancellationToken);
        return account is { Enabled: true, Attributes: not null } && account.Id == login.Subject &&
            account.Attributes.TryGetValue(FirstInstallAdministratorAttribute, out var values) &&
            values is ["true"];
    }

    // An unbound reservation may recover only a disabled account bearing its exact admin-only marker.
    // A bound reservation must use the persisted provider subject, never a username lookup.
    internal async Task<FirstInstallProviderAccount?> PrepareFirstInstallAsync(string username, Guid marker,
        string? boundSubject, string temporaryPassword, CancellationToken cancellationToken)
    {
        if (!await HasProtectedAttributeAsync(FirstInstallMarkerAttribute, cancellationToken))
        {
            throw new InvalidOperationException("The identity provider lacks the protected first-install marker.");
        }

        if (boundSubject is not null)
        {
            return await ReadFirstInstallAsync(boundSubject, username, marker, cancellationToken);
        }

        using var find = new HttpRequestMessage(HttpMethod.Get,
            $"{options.UsersUri}?exact=true&max=2&username={Uri.EscapeDataString(username)}");
        using var found = await SendAsync(find, cancellationToken);
        found.EnsureSuccessStatusCode();
        var users = await found.Content.ReadFromJsonAsync<ProviderAccount[]>(cancellationToken);
        if (users is null)
        {
            throw new InvalidDataException("The identity provider returned no account search result.");
        }

        if (users.Length != 0)
        {
            return users is [{ Id: { Length: > 0 and <= 255 } id }]
                ? await ReadFirstInstallAsync(id, username, marker, cancellationToken)
                : null;
        }

        using var create = new HttpRequestMessage(HttpMethod.Post, options.UsersUri)
        {
            Content = JsonContent.Create(new
            {
                username,
                enabled = false,
                requiredActions = new[] { "UPDATE_PASSWORD" },
                credentials = new[] { new { type = "password", value = temporaryPassword, temporary = true } },
                attributes = new Dictionary<string, string[]> { [FirstInstallMarkerAttribute] = [marker.ToString("D")] }
            })
        };
        using var response = await SendAsync(create, cancellationToken);
        if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest)
        {
            // A competing retry may have created the account; the next invocation re-reads the reservation.
            return null;
        }

        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.Created || response.Headers.Location is not { } location ||
            !TryReadSubject(location, out var subject))
        {
            throw new InvalidDataException("The identity provider did not return a created account reference.");
        }

        return await ReadFirstInstallAsync(subject, username, marker, cancellationToken);
    }

    internal async Task<FirstInstallProviderAccount?> ReadFirstInstallAsync(string subject, string username,
        Guid marker, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{options.UsersUri}/{Uri.EscapeDataString(subject)}");
        using var response = await SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var account = await response.Content.ReadFromJsonAsync<MarkedProviderAccount>(cancellationToken);
        return account is { Enabled: bool enabled, Attributes: not null } && account.Id == subject &&
            account.Username == username &&
            account.Attributes.TryGetValue(FirstInstallMarkerAttribute, out var values) &&
            values is [var value] && value == marker.ToString("D")
            ? new(new(options.Issuer, subject), enabled)
            : null;
    }

    private async Task<bool> HasProtectedAttributeAsync(string name, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{options.UsersUri}/profile");
        using var response = await SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var profile = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!profile.RootElement.TryGetProperty("attributes", out var attributes))
        {
            return false;
        }

        return attributes.EnumerateArray().Any(attribute =>
            attribute.GetProperty("name").GetString() == name &&
            attribute.TryGetProperty("permissions", out var permissions) &&
            AdminOnly(permissions, "view") && AdminOnly(permissions, "edit"));

        static bool AdminOnly(JsonElement permissions, string name) =>
            permissions.TryGetProperty(name, out var roles) && roles.GetArrayLength() == 1 &&
            roles[0].GetString() == "admin";
    }

    private sealed record MarkedProviderAccount(string Id, string Username, bool? Enabled,
        Dictionary<string, string[]>? Attributes);

    internal async Task EnableAsync(string subject, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"{options.UsersUri}/{Uri.EscapeDataString(subject)}")
        {
            Content = JsonContent.Create(new { enabled = true })
        };
        using var response = await SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task<PreparedAccount?> FindExistingAsync(string username, CancellationToken cancellationToken)
    {
        using var find = new HttpRequestMessage(HttpMethod.Get,
            $"{options.UsersUri}?exact=true&max=2&username={Uri.EscapeDataString(username)}");
        using var response = await SendAsync(find, cancellationToken);
        response.EnsureSuccessStatusCode();
        var users = await response.Content.ReadFromJsonAsync<ProviderAccount[]>(cancellationToken);
        return users is [{ Id: { Length: > 0 and <= 255 } id, Username: var existing }] &&
            string.Equals(username, existing, StringComparison.OrdinalIgnoreCase)
            ? new(new(options.Issuer, id), false)
            : null;
    }

    private bool TryReadSubject(Uri location, out string subject)
    {
        var uri = location.IsAbsoluteUri ? location : new Uri(options.UsersUri, location);
        var parent = options.UsersUri.AbsolutePath + "/";
        subject = uri.AbsolutePath.StartsWith(parent, StringComparison.Ordinal)
            ? Uri.UnescapeDataString(uri.AbsolutePath[parent.Length..])
            : "";
        return uri.GetLeftPart(UriPartial.Authority) == options.UsersUri.GetLeftPart(UriPartial.Authority) &&
            subject.Length is > 0 and <= 255 && !subject.Contains('/');
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = options.ProvisioningClientId,
            ["client_secret"] = options.ProvisioningClientSecret
        });
        using var tokenResponse = await client.PostAsync($"{options.Issuer}/protocol/openid-connect/token",
            credentials, cancellationToken);
        tokenResponse.EnsureSuccessStatusCode();
        var token = await tokenResponse.Content.ReadFromJsonAsync<ProviderToken>(cancellationToken);
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            throw new InvalidDataException("The identity provider did not return a provisioning access token.");
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return await client.SendAsync(request, cancellationToken);
    }

    private sealed record ProviderAccount(string Id, string Username);
    private sealed record ProviderToken([property: JsonPropertyName("access_token")] string AccessToken);
}
