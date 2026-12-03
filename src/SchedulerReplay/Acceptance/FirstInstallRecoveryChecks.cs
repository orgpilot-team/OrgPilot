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
    internal static async Task RunAsync(FirstInstallStore store, ConfigurationDbContext db, FirstInstallPlan plan,
        Guid marker, ProductLoginOptions settings)
    {
        using var handler = new DropMutationResponse(settings.UsersUri);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        var provider = new KeycloakAccountProvisioner(client, settings);
        var service = new FirstInstallProvisioning(store, provider);
        var password = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        var ct = CancellationToken.None;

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
        await using var dataSource = NpgsqlDataSource.Create(db.Database.GetConnectionString()!);
        var identities = new ManagerIdentityStore(dataSource);
        var login = new VerifiedLogin(plan.Issuer, bound!.ProviderSubject!);
        Check(await identities.ResolveAsync(login, ct) is null,
            "Incomplete first-install binding does not confer manager identity");
        var account = await provider.ReadFirstInstallAsync(login.Subject, plan.Username, marker, ct);
        Check(account is { Enabled: true }, "The provider actually enabled the bound account");

        Check(await service.ResumeAsync(plan, password, ct), "Retry recovers the enabled account and completes");
        Check(await service.ResumeAsync(plan, password, ct), "Completed operation is safely repeatable");
        Check((await identities.ResolveAsync(login, ct))?.Id == plan.ManagerId,
            "Completed first-install binding resolves the assigned manager");
        Check(handler.Creates == 1 && handler.Enables == 1,
            "Recovery performs exactly one account creation and one enable");

        async Task ExpectLostResponseAsync()
        {
            try
            {
                await service.ResumeAsync(plan, password, ct);
            }
            catch (HttpRequestException) when (handler.LostResponse)
            {
                handler.LostResponse = false;
                return;
            }

            throw new InvalidOperationException("Expected a deliberately lost provider mutation response.");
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
