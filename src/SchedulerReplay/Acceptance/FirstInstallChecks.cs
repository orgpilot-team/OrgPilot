using Microsoft.EntityFrameworkCore;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Persistence;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

// Requires a dedicated empty product database migrated with Backend and Worker migrations.
// The fixture deliberately completes the installation; never run it against a real product database.
internal static class FirstInstallChecks
{
    internal static async Task RunAsync(string connection, ProductLoginOptions? settings = null)
    {
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(options, connection);
        await using var db = new ConfigurationDbContext(options.Options);
        var validator = new ConfigurationValidator(new PostgreSqlKpiCatalog(connection));
        var store = new FirstInstallStore(db, validator);
        var ct = CancellationToken.None;

        Check(await store.ReadAsync(ct) is null, "Dedicated database has no bootstrap reservation");
        var plan = new FirstInstallPlan(Guid.NewGuid(), settings?.Issuer ?? "https://bootstrap-test.invalid/realms/product",
            settings is null ? "administrator-test" : await FirstInstallRecoveryChecks.ReadAdministratorSubjectAsync(settings),
            "Acceptance organization", "First manager", "first-manager");
        var candidate = plan.BuildCandidate();
        Check(candidate.SubmittedDay == 0 && candidate.EffectiveDay == 1 && candidate.Id == plan.BuildCandidate().Id,
            "Genesis revision is deterministic without a calendar or dataset");
        await validator.ValidateAsync(candidate, ct);
        Check(!(plan with { Username = "Bad Username" }).IsValid(), "Malformed account name is rejected");

        await using var otherDb = new ConfigurationDbContext(options.Options);
        var otherStore = new FirstInstallStore(otherDb, validator);
        var other = plan with { OperationId = Guid.NewGuid(), Username = "other-manager" };
        var results = await Task.WhenAll(store.ReserveAsync(plan, ct), otherStore.ReserveAsync(other, ct));
        Check(results.Count(result => result is not null) == 1, "Exactly one concurrent operation reserves installation");
        var reserved = results.Single(result => result is not null)!;
        plan = reserved.Plan;
        candidate = plan.BuildCandidate();
        var retry = await store.ReserveAsync(plan, ct);
        Check(retry == reserved, "Same confirmed operation resumes with the same provider marker");
        Check(await store.ReserveAsync(plan with { OrganizationName = "Changed" }, ct) is null,
            "Changed confirmation cannot reuse the reservation");

        var login = new VerifiedLogin(plan.Issuer, "new-provider-account");
        Check(!await store.CompleteAsync(plan, login, ct), "Cannot complete before binding");
        Check(!await store.BindAsync(plan, new(plan.Issuer, plan.AdministratorSubject), ct),
            "Administrator cannot be bound as the first manager");
        Check(!await store.BindAsync(plan, new("https://wrong.invalid", login.Subject), ct),
            "Provider issuer must match");
        if (settings is not null)
        {
            await FirstInstallRecoveryChecks.RunAsync(store, db, plan, reserved.ProviderMarker, settings);
            var recovered = await store.ReadAsync(ct);
            Check(recovered is { Completed: true, ProviderSubject: not null },
                "Real provider recovery completed the stored operation");
            login = new VerifiedLogin(plan.Issuer, recovered!.ProviderSubject!);
        }
        else
        {
            Check(await store.BindAsync(plan, login, ct), "Initial revision and separate identity binding recorded together");
        }
        Check(await otherStore.BindAsync(plan, login, ct), "Binding retry is idempotent");
        Check(!await store.BindAsync(plan, login with { Subject = "different-account" }, ct),
            "Cannot replace the bound identity");

        var versions = new ConfigurationVersionReader(db);
        if (settings is null)
        {
            Check(ConfigurationVersionReader.References(await versions.ResolveAsync(1, ct)).OrganizationRevisionId is null,
                "Incomplete bootstrap has no effective organization");
        }
        Check(await otherStore.CompleteAsync(plan, login, ct), "Bound operation completes");
        Check(await store.CompleteAsync(plan, login, ct), "Completion retry is idempotent");
        foreach (var day in new[] { 1, 2, 91 })
        {
            Check(ConfigurationVersionReader.References(await versions.ResolveAsync(day, ct)).OrganizationRevisionId
                == candidate.Id, "Initial organization effective at product ordinal " + day);
        }

        Check(ConfigurationVersionReader.References(await versions.ResolveAsync(1, "evaluation-test", ct))
            .OrganizationRevisionId is null, "Evaluation selection excludes product genesis");
        Check(await store.ReserveAsync(other with { OperationId = Guid.NewGuid() }, ct) is null,
            "Completed installation cannot be reserved again");
        var completed = await store.ReadAsync(ct);
        Check(completed is { Completed: true } && completed.CandidateId == candidate.Id,
            "Completion is persisted across store instances");

        static void Check(bool success, string name)
        {
            if (!success)
            {
                throw new InvalidOperationException("First-install check failed: " + name);
            }

            Console.WriteLine("PASS " + name);
        }
    }
}
