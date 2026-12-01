using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.Acceptance;

internal static class AccountProvisioningChecks
{
    internal static async Task RunAsync()
    {
        const string issuer = "http://localhost:8081/realms/orgpilot";
        var users = new Uri("http://localhost:8081/admin/realms/orgpilot/users");
        var settings = new ProductLoginOptions(issuer, "web", "test-value", "provision", "test-value",
            users, CookieSecurePolicy.SameAsRequest);
        var input = new ProductLogin.CreateManagerAccount("sample-manager", "temporary-fixture-password", "M07");
        var checks = 0;
        using var provider = new ProviderFixture(users);
        using var client = new HttpClient(provider);
        var provisioner = new KeycloakAccountProvisioner(client, settings);

        var prepared = await provisioner.PrepareAsync(input, default);
        Check(prepared is { Created: true, Login.Subject: "fixture-account" } && prepared.Login.Issuer == issuer &&
            provider.AccountWasCreatedDisabled && provider.PasswordWasTemporary && provider.SentServiceCredential &&
            !provider.Enabled, "Provisioning creates a disabled account with a temporary password");

        await provisioner.EnableAsync(prepared!.Login.Subject, default);
        Check(provider.Enabled, "Provider can activate the account by the verified subject after binding");

        var existing = await provisioner.PrepareAsync(input, default);
        Check(existing is { Created: false, Login.Subject: "fixture-account" },
            "Provider conflict returns an existing subject without treating it as a new binding");

        var production = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Issuer"] = issuer
        }).Build();
        var rejected = false;
        try
        {
            ProductLoginOptions.Read(production, development: false);
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("HTTPS", StringComparison.Ordinal))
        {
            rejected = true;
        }

        Check(rejected, "Insecure provider configuration is rejected outside development");
        Console.WriteLine($"Passed: {checks}, Failed: 0, Skipped: 0");

        void Check(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidOperationException(name);
            }

            checks++;
            Console.WriteLine($"PASS {name}");
        }
    }

    private sealed class ProviderFixture(Uri users) : HttpMessageHandler
    {
        internal bool SentServiceCredential { get; private set; }
        internal bool AccountWasCreatedDisabled { get; private set; }
        internal bool PasswordWasTemporary { get; private set; }
        internal bool Enabled { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsolutePath.EndsWith("/token", StringComparison.Ordinal) == true)
            {
                var form = await request.Content!.ReadAsStringAsync(cancellationToken);
                SentServiceCredential = form.Contains("grant_type=client_credentials", StringComparison.Ordinal) &&
                    form.Contains("client_id=provision", StringComparison.Ordinal);
                return JsonResponse("""{"access_token":"provisioning-fixture"}""");
            }

            if (request.Headers.Authorization?.Parameter != "provisioning-fixture")
            {
                return new(HttpStatusCode.Unauthorized);
            }

            if (request.Method == HttpMethod.Post && request.RequestUri == users)
            {
                if (AccountWasCreatedDisabled)
                {
                    return new(HttpStatusCode.Conflict);
                }

                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                AccountWasCreatedDisabled = !body.RootElement.GetProperty("enabled").GetBoolean();
                PasswordWasTemporary = body.RootElement.GetProperty("credentials")[0].GetProperty("temporary").GetBoolean() &&
                    body.RootElement.GetProperty("requiredActions")[0].GetString() == "UPDATE_PASSWORD";
                return new(HttpStatusCode.Created)
                {
                    Headers = { Location = new Uri(users + "/fixture-account") }
                };
            }

            if (request.Method == HttpMethod.Put && request.RequestUri?.AbsolutePath == users.AbsolutePath + "/fixture-account")
            {
                using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Enabled = body.RootElement.GetProperty("enabled").GetBoolean();
                return new(HttpStatusCode.NoContent);
            }

            if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == users.AbsolutePath)
            {
                return JsonResponse("""[{"id":"fixture-account","username":"sample-manager"}]""");
            }

            return new(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        };
    }
}
