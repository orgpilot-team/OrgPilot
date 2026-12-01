using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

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
