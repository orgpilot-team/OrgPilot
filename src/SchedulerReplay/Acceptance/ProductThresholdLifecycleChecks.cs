using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

// Run only after the real authenticated HTTP fixture has approved its first
// threshold change and the database invariants have been checked. The disposable
// database retains the subsequent approvals until CI destroys the installation.
internal static class ProductThresholdLifecycleChecks
{
    internal static async Task RunAsync(string connection)
    {
        var ct = CancellationToken.None;
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(options, connection);
        await using var db = new ConfigurationDbContext(options.Options);
        await using var source = NpgsqlDataSource.Create(connection);
        var catalog = new PostgreSqlKpiCatalog(connection);
        var registry = new PostgreSqlThresholdRegistry(connection, catalog);
        var versions = new ConfigurationVersionReader(db);
        var identities = new ManagerIdentityStore(source);
        var authority = new CurrentConfigurationAuthorization(identities, versions, new AccessPolicy(),
            new AuditService(new PostgreSqlAuditStore(source)));

        // Recover the actual completed provider binding from the disposable fixture,
        // never use an arbitrary actor supplied by a request.
        VerifiedLogin login;
        string manager;
        await using (var command = source.CreateCommand("""
            SELECT issuer, provider_subject, manager_id FROM configuration.first_install
            WHERE completed_at IS NOT NULL
                AND EXISTS (SELECT 1 FROM scoped_evidence.projections WHERE snapshot_id='http-command-fixture')
            """))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            Check(await reader.ReadAsync(ct), "Lifecycle requires the completed disposable HTTP fixture");
            login = new VerifiedLogin(reader.GetString(0), reader.GetString(1));
            manager = reader.GetString(2);
            Check(!await reader.ReadAsync(ct), "Exactly one completed first-install binding");
        }

        Check((await identities.ResolveAsync(login, ct))?.Id == manager,
            "Lifecycle uses the actual persisted manager identity");
        var initial = await (from candidate in db.Candidates.AsNoTracking()
                             join approval in db.Approvals.AsNoTracking() on candidate.Id equals approval.CandidateId
                             where candidate.CommandId.StartsWith(ProductThresholdChange.CommandPrefix) &&
                                 candidate.Key == "HTTP_TARGET"
                             select candidate).SingleAsync(ct);
        var payload = JsonSerializer.Deserialize<ProductThresholdChange>(initial.PayloadJson)
            ?? throw new InvalidDataException("Initial HTTP threshold payload is missing.");
        Check(payload.Target == 21.125m && payload.Warn == 18m && initial.ActorId == manager,
            "First real HTTP approval is the exact lifecycle starting point");

        var settings = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var firstDay = settings.GetValue<DateOnly?>("DecisionFollowUp:FirstBusinessDay")
            ?? throw new InvalidDataException("The isolated HTTP fixture needs its trusted calendar.");
        var clock = new FixtureClock();
        void SetDay(int day)
        {
            clock.Now = new DateTimeOffset(firstDay.AddDays(day - 1).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
            Check(ProductBusinessCalendar.Resolve(settings, clock).Day == day, "Trusted test calendar resolves requested ordinal");
        }

        var service = new ProductThresholdService(db, new ConfigurationStore(db),
            new ConfigurationValidator(catalog), versions, authority, catalog, registry, settings, clock);
        var day = initial.EffectiveDay;
        SetDay(day);
        var first = await ReferenceAsync(day);
        Check(first.DefinitionId == payload.DefinitionVersion && first.ThresholdProof == payload.ThresholdProof,
            "First approved derivative is active at its exact effective day");

        var second = await service.PreviewAsync(login,
            new(Guid.NewGuid(), "HTTP_TARGET", "ORG", first.DefinitionId, 22.25m, 19m), ct);
        Check(second.PreviousTarget == 21.125m && second.PreviousWarn == 18m &&
            second.Target == 22.25m && second.Warn == 19m && second.EffectiveDay == day + 1,
            "A second operational preview uses the active derivative as its base");
        Check(await ReferenceAsync(day + 1) == first,
            "Second preview alone does not activate a new version");
        await service.ConfirmAsync(login, new(second.CandidateId, true), ct);
        var secondReference = await ReferenceAsync(day + 1);
        Check(await ReferenceAsync(day) == first &&
            secondReference.DefinitionId == second.DefinitionId &&
            secondReference.ThresholdProof == first.ThresholdProof,
            "Second approval preserves historical configuration and inherits only the original certified proof");
        Check(await catalog.FindEligibleAsync(second.DefinitionId, null, ct) is null &&
            await catalog.FindOperationalEligibleAsync(second.DefinitionId, first.ThresholdProof!, ct)
                is { Target: 22.25m, Warn: 19m, Crit: 15m },
            "Chained derivative is operationally eligible without fabricating parity");

        SetDay(day + 1);
        await RefusedAsync(() => service.PreviewAsync(login,
            new(Guid.NewGuid(), "HTTP_TARGET", "ORG", first.DefinitionId, 23m, 19m), ct));
        await RefusedAsync(() => service.ConfirmAsync(login, new(second.CandidateId, true), ct));
        Check(true, "Stale base and late confirmation cannot alter the active version");

        var restored = await service.PreviewAsync(login,
            new(Guid.NewGuid(), "HTTP_TARGET", "ORG", secondReference.DefinitionId, 20m, 18m), ct);
        Check(restored.DefinitionId == payload.ThresholdProof.CertifiedDefinitionId &&
            restored.PreviousTarget == 22.25m && restored.EffectiveDay == day + 2,
            "Restoring original thresholds reuses the immutable certified definition");
        await service.ConfirmAsync(login, new(restored.CandidateId, true), ct);
        SetDay(day + 2);
        var final = await ReferenceAsync(day + 2);
        Check(final.DefinitionId == payload.ThresholdProof.CertifiedDefinitionId &&
            final.ThresholdProof == first.ThresholdProof &&
            await ReferenceAsync(day) == first && await ReferenceAsync(day + 1) == secondReference,
            "Restoration becomes effective only on D+1 and retains both historical versions");

        async Task<KpiVersionReference> ReferenceAsync(int ordinal) =>
            ConfigurationVersionReader.References(await versions.ResolveAsync(ordinal, ct))
                .KpiVersions.Single(reference => reference.KpiId == "HTTP_TARGET");

        static async Task RefusedAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (InvalidOperationException)
            {
                return;
            }
            throw new InvalidDataException("Expected stale threshold proposal to be refused.");
        }

        static void Check(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidDataException("Product threshold lifecycle check failed: " + name);
            }
            Console.WriteLine("PASS " + name);
        }
    }

    private sealed class FixtureClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
