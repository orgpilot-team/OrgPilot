using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Persistence;

namespace OrgPilot.Acceptance;

// Fault injection discards successful real Keycloak responses, simulating a lost response after commit.
// Only a disposable identity realm and empty migrated product database may run this fixture.
internal static class FirstInstallRecoveryChecks
{
    internal static async Task<string> ReadAdministratorSubjectAsync(ProductLoginOptions settings)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = settings.ProvisioningClientId,
            ["client_secret"] = settings.ProvisioningClientSecret
        });
        using var token = await client.PostAsync(settings.Issuer + "/protocol/openid-connect/token", credentials);
        token.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await token.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            json.RootElement.GetProperty("access_token").GetString());
        var username = Environment.GetEnvironmentVariable("ORGPILOT_FIRST_ADMIN_USERNAME")
            ?? throw new InvalidOperationException("Missing disposable deployment administrator username.");
        using var response = await client.GetAsync(
            $"{settings.UsersUri}?exact=true&max=2&username={Uri.EscapeDataString(username)}");
        response.EnsureSuccessStatusCode();
        using var users = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        if (users.RootElement.GetArrayLength() != 1)
        {
            throw new InvalidOperationException("Expected one disposable deployment administrator.");
        }

        return users.RootElement[0].GetProperty("id").GetString()
            ?? throw new InvalidDataException("Missing administrator subject.");
    }

    internal static async Task RunAsync(FirstInstallStore store, ConfigurationDbContext db, FirstInstallPlan plan,
        Guid marker, ProductLoginOptions settings)
    {
        using var handler = new DropMutationResponse(settings.UsersUri);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        var provider = new KeycloakAccountProvisioner(client, settings);
        var service = new FirstInstallProvisioning(store, provider);
        await using var dataSource = NpgsqlDataSource.Create(db.Database.GetConnectionString()!);
        var authorization = new FirstInstallAuthorization(provider);
        var application = new FirstInstallApplication(authorization, service, new FirstInstallAudit(dataSource));
        var administrator = new VerifiedLogin(plan.Issuer, plan.AdministratorSubject);
        var password = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var ct = CancellationToken.None;

        Check(await authorization.IsEligibleAsync(administrator, ct),
            "Verified deployment administrator is eligible");
        Check(!await authorization.IsEligibleAsync(new(plan.Issuer, Guid.NewGuid().ToString("D")), ct),
            "Unrelated provider subject is not eligible");
        Check(await application.ConfirmAsync(administrator, plan, false, password, ct) == FirstInstallOutcome.Invalid
              && handler.Creates == 0, "Missing explicit confirmation cannot provision an account");
        await ExpectLostResponseAsync();
        var reserved = await store.ReadAsync(ct);
        Check(reserved is { ProviderSubject: null, Completed: false },
            "Lost create response leaves a recoverable reservation");
        Check(await provider.PrepareFirstInstallAsync(plan.Username, Guid.NewGuid(), null, password, ct) is null,
            "Same username without the exact marker is rejected");

        await ExpectLostResponseAsync();
        var bound = await store.ReadAsync(ct);
        Check(bound is { ProviderSubject: not null, Completed: false },
            "Lost enable response retains the verified local binding");
        Check(ConfigurationVersionReader.References(await new ConfigurationVersionReader(db)
            .ResolveAsync(1, ct)).OrganizationRevisionId is null,
            "Organization remains inactive after an ambiguous enable");
        var identities = new ManagerIdentityStore(dataSource);
        var login = new VerifiedLogin(plan.Issuer, bound!.ProviderSubject!);
        Check(await identities.ResolveAsync(login, ct) is null,
            "Incomplete first-install binding does not confer manager identity");
        var current = new CurrentConfigurationAuthorization(identities, new ConfigurationVersionReader(db),
            new AccessPolicy(), new AuditService(new PostgreSqlAuditStore(dataSource)));
        Check(!await current.CanManageAsync(login, null, ct),
            "Incomplete bootstrap cannot grant current configuration authority");
        var account = await provider.ReadFirstInstallAsync(login.Subject, plan.Username, marker, ct);
        Check(account is { Enabled: true }, "The provider actually enabled the bound account");

        Check(await application.ConfirmAsync(administrator, plan, true, password, ct) == FirstInstallOutcome.Completed,
            "Retry recovers the enabled account and completes");
        Check(await application.ConfirmAsync(administrator, plan, true, password, ct) == FirstInstallOutcome.Completed,
            "Completed operation is safely repeatable");
        Check(!await authorization.IsEligibleAsync(login, ct),
            "First manager has no deployment-administrator marker");
        Check(await application.ConfirmAsync(administrator, plan with { OperationId = Guid.NewGuid() },
            true, password, ct) == FirstInstallOutcome.Conflict, "A different operation cannot restart installation");
        await using var grants = dataSource.CreateCommand("""
            SELECT has_column_privilege(current_user, 'configuration.first_install_audit', 'attempt_id', 'INSERT')
                AND NOT has_table_privilege(current_user, 'configuration.first_install_audit', 'SELECT')
                AND NOT has_table_privilege(current_user, 'configuration.first_install_audit', 'UPDATE')
                AND NOT has_table_privilege(current_user, 'configuration.first_install_audit', 'DELETE')
            """);
        Check(await grants.ExecuteScalarAsync(ct) is true, "Runtime audit storage is append-only");
        Check((await identities.ResolveAsync(login, ct))?.Id == plan.ManagerId,
            "Completed first-install binding resolves the assigned manager");
        Check(await current.CanManageAsync(login, null, ct),
            "Completed Senior Manager can configure without a snapshot or calendar");
        Check(!await current.CanManageAsync(administrator, null, ct) &&
            !await current.CanManageAsync(new(plan.Issuer, "unrelated-subject"), null, ct) &&
            !await current.CanManageAsync(null, null, ct),
            "Account administrator, unrelated and anonymous logins lack configuration authority");
        Check(handler.Creates == 1 && handler.Enables == 1,
            "Recovery performs exactly one account creation and one enable");

        async Task ExpectLostResponseAsync()
        {
            Check(await application.ConfirmAsync(administrator, plan, true, password, ct) ==
                FirstInstallOutcome.RetryRequired && handler.LostResponse,
                "Ambiguous provider response is retryable");
            handler.LostResponse = false;
        }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException("First-install recovery check failed: " + name);
        }

        Console.WriteLine("PASS " + name);
    }

    private sealed class DropMutationResponse(Uri users) : DelegatingHandler(new HttpClientHandler())
    {
        internal int Creates { get; private set; }
        internal int Enables { get; private set; }
        internal bool LostResponse { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            var create = request.Method == HttpMethod.Post && request.RequestUri == users;
            var enable = request.Method == HttpMethod.Put &&
                request.RequestUri?.AbsolutePath.StartsWith(users.AbsolutePath + "/", StringComparison.Ordinal) == true;
            if (create)
            {
                Creates++;
            }
            if (enable)
            {
                Enables++;
            }

            if (response.IsSuccessStatusCode && (create && Creates == 1 || enable && Enables == 1))
            {
                response.Dispose();
                LostResponse = true;
                throw new HttpRequestException("Simulated loss of a committed provider response.");
            }

            return response;
        }
    }
}
