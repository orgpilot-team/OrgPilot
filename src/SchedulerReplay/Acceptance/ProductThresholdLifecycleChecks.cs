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

        var service = new ProductThresholdService(new ProductConfigurationPersistence(db, source), new ConfigurationStore(db),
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

        var managementRegistry = new PostgreSqlManagedKpiRegistry(connection, catalog);
        var management = new ProductManagementService(new ProductConfigurationPersistence(db, source), new ConfigurationStore(db), new ConfigurationValidator(catalog),
            versions, authority, catalog, managementRegistry, settings, clock);
        var org = await authority.RequireSeniorAsync(login, day + 2, ct);
        const string unitId = "U_FIXTURE";
        const string teamId = "T_FIXTURE";
        var unitLogin = new VerifiedLogin(login.Issuer, "fixture-unit-" + Guid.NewGuid().ToString("N"));
        var teamLogin = new VerifiedLogin(login.Issuer, "fixture-team-" + Guid.NewGuid().ToString("N"));
        const string unitManager = "fixture-unit";
        const string teamManager = "fixture-team";
        Check(await identities.BindAsync(unitLogin, unitManager, "fixture-admin", ct) &&
            await identities.BindAsync(teamLogin, teamManager, "fixture-admin", ct),
            "Independent fixture managers have persisted identity bindings");
        var orgPreview = await management.PreviewOrganizationAsync(login, new(Guid.NewGuid(), org.OrganizationVersion,
            [.. org.Organization.Units, new(unitId, "ORG", unitManager)],
            [new(teamId, unitId, teamManager)],
            [.. org.Organization.Managers, new(unitManager, unitId), new(teamManager, teamId)], []), ct);
        await management.ConfirmAsync(login, new(orgPreview.CandidateId, true), CandidateKind.Organization, ct);
        SetDay(day + 3);
        Check(await authority.ResolvePriorityAsync(unitLogin, day + 3, ct) is { ScopeId: "U_FIXTURE" } &&
            await authority.ResolvePriorityAsync(teamLogin, day + 3, ct) is { ScopeId: "T_FIXTURE" },
            "Organization command activates manager assignments at D+1");
        var draft = new ManagedKpiPreviewCommand(Guid.NewGuid(), "P_TICKETS", teamId, null, null, null,
            "Tickets", "count", $"SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets WHERE team_id = '{teamId}' GROUP BY CAST(created_at AS date)",
            1, "20", "18", "15", 2, 0);
        await ForbiddenAsync(() => management.PreviewKpiAsync(unitLogin, draft, ct));
        await ForbiddenAsync(() => management.PreviewOrganizationAsync(teamLogin, new(Guid.NewGuid(), orgPreview.CandidateId,
            [], [], [], []), ct));
        await RefusedNativeAsync(() => management.PreviewKpiAsync(login, draft with { Sql = "SELECT pg_sleep(10)" }, ct));
        var native = await management.PreviewKpiAsync(login, draft, ct);
        await ForbiddenAsync(() => management.ConfirmAsync(teamLogin, new(native.CandidateId, true), CandidateKind.KpiDefinition, ct));
        await management.ConfirmAsync(login, new(native.CandidateId, true), CandidateKind.KpiDefinition, ct);
        Check(await catalog.FindEligibleAsync(native.DefinitionId, null, ct) is null,
            "Native registration does not create evaluation parity");
        SetDay(day + 4);
        var nativeRef = ConfigurationVersionReader.References(await versions.ResolveAsync(day + 4, ct))
            .KpiVersions.Single(v => v.KpiId == "P_TICKETS");
        Check(nativeRef.DefinitionId == native.DefinitionId && nativeRef.ThresholdProof is not null,
            "Native KPI has a pinned product eligibility proof");
        await ForbiddenAsync(() => service.PreviewAsync(teamLogin, new(Guid.NewGuid(), "HTTP_TARGET", "ORG",
            final.DefinitionId, 30m, 19m), ct));
        var unitThreshold = await service.PreviewAsync(unitLogin, new(Guid.NewGuid(), "P_TICKETS", teamId,
            native.DefinitionId, 23m, 19m), ct);
        await ForbiddenAsync(() => service.ConfirmAsync(teamLogin, new(unitThreshold.CandidateId, true), ct));
        await service.ConfirmAsync(unitLogin, new(unitThreshold.CandidateId, true), ct);
        var priority = new ProductPriorityService(new ProductConfigurationPersistence(db, source), new ConfigurationStore(db), new ConfigurationValidator(catalog),
            versions, authority, new AccessPolicy(), new ProductKpiScopeReader(source), settings, clock);
        var ownPriority = await priority.PreviewAsync(teamLogin, new(Guid.NewGuid(), ["P_TICKETS"]), ct);
        await ForbiddenAsync(() => priority.ConfirmAsync(unitLogin, new(ownPriority.CandidateId, true), ct));
        await priority.ConfirmAsync(teamLogin, new(ownPriority.CandidateId, true), ct);
        SetDay(day + 5);
        var activeNative = ConfigurationVersionReader.References(await versions.ResolveAsync(day + 5, ct))
            .KpiVersions.Single(v => v.KpiId == "P_TICKETS");
        var teamThreshold = await service.PreviewAsync(teamLogin, new(Guid.NewGuid(), "P_TICKETS", teamId,
            activeNative.DefinitionId, 24m, 19m), ct);
        await service.ConfirmAsync(teamLogin, new(teamThreshold.CandidateId, true), ct);
        SetDay(day + 6);
        var currentNative = ConfigurationVersionReader.References(await versions.ResolveAsync(day + 6, ct))
            .KpiVersions.Single(v => v.KpiId == "P_TICKETS");
        var advanced = await management.PreviewKpiAsync(login, draft with { CommandId = Guid.NewGuid(),
            CurrentDefinitionId = currentNative.DefinitionId, Target = "24", Warn = "19", Crit = "16", EscalateAfterDays = 4 }, ct);
        await management.ConfirmAsync(login, new(advanced.CandidateId, true), CandidateKind.KpiDefinition, ct);
        SetDay(day + 7);
        var finalNative = ConfigurationVersionReader.References(await versions.ResolveAsync(day + 7, ct))
            .KpiVersions.Single(v => v.KpiId == "P_TICKETS");
        Check(await catalog.FindPinnedAsync(finalNative, ct) is { Crit: 16m, EscalateAfterDays: 4 },
            "Senior Manager critical and escalation change is independently eligible at D+1");

        var managementReads = new ProductManagementReadService(new ProductConfigurationPersistence(db, source), versions, authority, catalog,
            managementRegistry, new AuditService(new PostgreSqlAuditStore(source)), settings, clock);
        await ForbiddenAsync(() => managementReads.OrganizationAsync(unitLogin, ct));
        await ForbiddenAsync(() => managementReads.CatalogAsync(teamLogin, "active", null, null, null, ct));
        var disableRequest = new KpiAvailabilityCommand(Guid.NewGuid(), "P_TICKETS", teamId,
            finalNative.DefinitionId, true);
        await ForbiddenAsync(() => management.PreviewAvailabilityAsync(unitLogin, disableRequest, ct));
        var disable = await management.PreviewAvailabilityAsync(login, disableRequest, ct);
        await ForbiddenAsync(() => management.ConfirmAvailabilityAsync(teamLogin, new(disable.CandidateId, true), ct));
        await management.ConfirmAvailabilityAsync(login, new(disable.CandidateId, true), ct);
        await management.ConfirmAvailabilityAsync(login, new(disable.CandidateId, true), ct);
        Check(!(await NativeReferenceAsync(day + 7)).Disabled && (await NativeReferenceAsync(day + 8)).Disabled,
            "Approved availability tombstone changes only next-day state");
        SetDay(day + 8);
        var disabled = await NativeReferenceAsync(day + 8);
        Check(disabled.DefinitionId == finalNative.DefinitionId && disabled.ThresholdProof == finalNative.ThresholdProof,
            "Disabling preserves the registered definition and its proof");
        await RefusedAsync(() => service.PreviewAsync(teamLogin,
            new(Guid.NewGuid(), "P_TICKETS", teamId, disabled.DefinitionId, 25m, 19m), ct));
        await RefusedAsync(() => priority.PreviewAsync(teamLogin, new(Guid.NewGuid(), ["P_TICKETS"]), ct));
        var catalogPage = await managementReads.CatalogAsync(login, "active", null, 100, null, ct);
        Check(catalogPage.Items.Single(i => i.KpiId == "P_TICKETS") is { Disabled: true, Status: "registered" },
            "Senior management catalog retains the disabled KPI for explicit reactivation");
        var reenable = await management.PreviewAvailabilityAsync(login,
            new(Guid.NewGuid(), "P_TICKETS", teamId, disabled.DefinitionId, false), ct);
        await management.ConfirmAvailabilityAsync(login, new(reenable.CandidateId, true), ct);
        SetDay(day + 9);
        Check(!(await NativeReferenceAsync(day + 9)).Disabled && (await NativeReferenceAsync(day + 8)).Disabled &&
            (await NativeReferenceAsync(day + 9)).DefinitionId == finalNative.DefinitionId,
            "Reactivation reuses the exact definition and preserves historical disabled state");

        // Pure presentation revisions activate immediately and do not enter the
        // analytical configuration hash, even with multiple approvals in one day.
        var visualizationReader = new SharedVisualizationReader(db);
        var visualization = new ProductVisualizationService(new ProductConfigurationPersistence(db, source), new ConfigurationStore(db), new ConfigurationValidator(catalog),
            versions, authority, visualizationReader, settings, clock);
        var analyticalBefore = await versions.ResolveAsync(day+9, ct);
        var defaultSetting = await visualization.ReadAsync(login, "P_TICKETS", teamId, ct);
        Check(defaultSetting.ChartType == "line" && defaultSetting.Version is null, "Native KPI defaults to a compatible line chart");
        var visualRequest = new VisualizationPreviewCommand(Guid.NewGuid(), "P_TICKETS", teamId, finalNative.DefinitionId,
            defaultSetting.BaseVersion, "bar");
        await ForbiddenAsync(() => visualization.PreviewAsync(unitLogin, visualRequest, ct));
        await ForbiddenAsync(() => visualization.ReadAsync(teamLogin, "P_TICKETS", teamId, ct));
        var visualPreview = await visualization.PreviewAsync(login, visualRequest, ct);
        Check(visualPreview.EffectiveDay == day+9 && (await visualization.ReadAsync(login, "P_TICKETS", teamId, ct)).ChartType == "line",
            "Unconfirmed presentation proposal is inactive and has a same-day effective ordinal");
        await ForbiddenAsync(() => visualization.ConfirmAsync(teamLogin, new(visualPreview.CandidateId, true), ct));
        var competing = await visualization.PreviewAsync(login, visualRequest with {CommandId = Guid.NewGuid()}, ct);
        await visualization.ConfirmAsync(login, new(visualPreview.CandidateId, true), ct);
        await visualization.ConfirmAsync(login, new(visualPreview.CandidateId, true), ct);
        await RefusedAsync(() => visualization.ConfirmAsync(login, new(competing.CandidateId, true), ct));
        var bar = await visualization.ReadAsync(login, "P_TICKETS", teamId, ct);
        Check(bar.ChartType == "bar" && bar.Version == visualPreview.CandidateId &&
            (await versions.ResolveAsync(day+9, ct)).Version == analyticalBefore.Version,
            "Shared visualization applies immediately without changing analytical configuration");
        var line = await visualization.PreviewAsync(login, visualRequest with {CommandId = Guid.NewGuid(),
            BaseVersion = bar.BaseVersion, ChartType = "line"}, ct);
        await visualization.ConfirmAsync(login, new(line.CandidateId, true), ct);
        Check((await visualization.ReadAsync(login, "P_TICKETS", teamId, ct)).Version == line.CandidateId &&
            (await visualizationReader.ReadAsync("P_TICKETS", finalNative.DefinitionId, EvidenceProjectionVersion.Current,
                day+9, false, ct)).Version is null,
            "Multiple same-day presentation approvals follow the exact predecessor chain; historical reads use defaults");
        Check((await versions.ResolveAsync(day+10, ct)).Version == (await versions.ResolveAsync(day+9, ct)).Version,
            "Presentation changes do not enter future analytical configuration");

        var expanded = await managementRegistry.PreviewAsync(new("P_IMPRESSIONS", "ORG", "Impressions", "count",
            "SELECT date AS d, SUM(impressions) AS value FROM mkt_daily GROUP BY date", 1, 20, 18, 15, 2, 0),
            manager, null, null, ct);
        await managementRegistry.RegisterAsync(expanded, ct);
        Check(await catalog.FindOperationalEligibleAsync(expanded.Definition.Id, expanded.Proof, ct) is not null &&
            await catalog.FindEligibleAsync(expanded.Definition.Id, null, ct) is null,
            "Expanded native aggregate is registered with product evidence, never evaluation parity");

        // Reassignment uses a new validated native SQL definition and proof for
        // the new scope. Historical team references remain immutable.
        var moved = await management.PreviewKpiAsync(login, draft with
        {
            CommandId = Guid.NewGuid(), EntityId = "ORG", CurrentDefinitionId = finalNative.DefinitionId,
            Sql = "SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets GROUP BY CAST(created_at AS date)",
            Target = "24", Warn = "19", Crit = "16", EscalateAfterDays = 4
        }, ct);
        await management.ConfirmAsync(login, new(moved.CandidateId, true), CandidateKind.KpiDefinition, ct);
        Check((await NativeReferenceAsync(day + 9)).DefinitionId == finalNative.DefinitionId,
            "Native scope transfer does not alter today's calculation");
        SetDay(day + 10);
        var movedReference = await NativeReferenceAsync(day + 10);
        Check(movedReference.DefinitionId == moved.DefinitionId &&
            movedReference.ThresholdProof?.EntityId == "ORG" &&
            (await NativeReferenceAsync(day + 9)).ThresholdProof?.EntityId == teamId &&
            await catalog.FindOperationalEligibleAsync(movedReference.DefinitionId, finalNative.ThresholdProof!, ct) is null,
            "Native scope transfer uses a new exact proof and retains historical scope");
        var movedReceipt = await managementRegistry.ResolveManagementReceiptAsync(movedReference.DefinitionId,
            movedReference.ThresholdProof!, ct);
        var movedDefinition = await managementRegistry.ReadAsync(movedReference.DefinitionId, movedReceipt, ct);
        Check(movedDefinition?.Owner == manager && movedDefinition.EntityId == "ORG",
            "New definition ownership follows the approved destination manager");
        await ForbiddenAsync(() => priority.PreviewAsync(teamLogin, new(Guid.NewGuid(), ["P_TICKETS"]), ct));
        await ForbiddenAsync(() => service.PreviewAsync(teamLogin,
            new(Guid.NewGuid(), "P_TICKETS", "ORG", movedReference.DefinitionId, 25m, 19m), ct));

        // Explicit product registration, even of a previously certified
        // definition, may be disabled without deleting its evaluation receipt.
        var registeredBase = await ReferenceAsync(day + 10);
        var disableCertified = new KpiAvailabilityCommand(Guid.NewGuid(), "HTTP_TARGET", "ORG",
            registeredBase.DefinitionId, true);
        await ForbiddenAsync(() => management.PreviewAvailabilityAsync(unitLogin, disableCertified, ct));
        var disableBase = await management.PreviewAvailabilityAsync(login, disableCertified, ct);
        await management.ConfirmAvailabilityAsync(login, new(disableBase.CandidateId, true), ct);
        Check((await management.PreviewAvailabilityAsync(login, disableCertified, ct)).CandidateId == disableBase.CandidateId,
            "Exact availability preview retry remains idempotent after confirmation");
        SetDay(day + 11);
        var inactiveBase = await ReferenceAsync(day + 11);
        Check(inactiveBase.Disabled && inactiveBase.DefinitionId == registeredBase.DefinitionId &&
            await catalog.FindEligibleAsync(inactiveBase.DefinitionId, payload.ThresholdProof.CertifiedReceiptId, ct) is not null,
            "Disabling a registered certified KPI preserves its exact evaluation receipt");
        await RefusedAsync(() => priority.PreviewAsync(login, new(Guid.NewGuid(), ["HTTP_TARGET"]), ct));
        var enableBase = await management.PreviewAvailabilityAsync(login,
            new(Guid.NewGuid(), "HTTP_TARGET", "ORG", inactiveBase.DefinitionId, false), ct);
        await management.ConfirmAvailabilityAsync(login, new(enableBase.CandidateId, true), ct);
        SetDay(day + 12);
        Check(!(await ReferenceAsync(day + 12)).Disabled && (await ReferenceAsync(day + 11)).Disabled,
            "Certified product KPI reactivation is D+1 and history is immutable");

        // Validate each newly permitted shape through the real PostgreSQL
        // typed preview and registration function. These are inactive fixtures.
        string[] extraSql =
        [
            "SELECT CAST(created_at AS date) AS d, SUM(items) AS value FROM orders GROUP BY CAST(created_at AS date)",
            "SELECT CAST(created_at AS date) AS d, SUM(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)",
            "SELECT CAST(created_at AS date) AS d, AVG(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)",
            "SELECT CAST(created_at AS date) AS d, MIN(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)",
            "SELECT CAST(created_at AS date) AS d, MAX(order_value_toman) AS value FROM orders GROUP BY CAST(created_at AS date)",
            "SELECT date AS d, AVG(sessions) AS value FROM web_sessions GROUP BY date",
            "SELECT date AS d, AVG(clicks) AS value FROM mkt_daily GROUP BY date",
            "SELECT date AS d, AVG(spend_toman) AS value FROM mkt_daily GROUP BY date",
            "SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM crm_leads GROUP BY CAST(created_at AS date)",
            "SELECT CAST(at AS date) AS d, SUM(contract_value_toman) AS value FROM crm_lead_events GROUP BY CAST(at AS date)",
            "SELECT CAST(at AS date) AS d, SUM(amount_toman) AS value FROM order_events GROUP BY CAST(at AS date)",
            "SELECT CAST(answered_at AS date) AS d, AVG(score) AS value FROM csat GROUP BY CAST(answered_at AS date)",
            "SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tickets GROUP BY CAST(created_at AS date)",
            "SELECT CAST(created_at AS date) AS d, COUNT(*) AS value FROM tasks GROUP BY CAST(created_at AS date)"
        ];
        for (var index = 0; index < extraSql.Length; index++)
        {
            var plan = await managementRegistry.PreviewAsync(new("P_SQL_" + index, "ORG", "SQL fixture", "count",
                extraSql[index], 1, 20, 18, 15, 2, 0), manager, null, null, ct);
            await managementRegistry.RegisterAsync(plan, ct);
            Check(await catalog.FindOperationalEligibleAsync(plan.Definition.Id, plan.Proof, ct) is not null &&
                await catalog.FindEligibleAsync(plan.Definition.Id, null, ct) is null,
                "Expanded SQL shape " + index + " validated without evaluation parity");
        }

        async Task<KpiVersionReference> NativeReferenceAsync(int ordinal) =>
            ConfigurationVersionReader.References(await versions.ResolveAsync(ordinal, ct))
                .KpiVersions.Single(v => v.KpiId == "P_TICKETS");

        static async Task ForbiddenAsync(Func<Task> action)
        {
            try { await action(); } catch (UnauthorizedAccessException) { return; }
            throw new InvalidDataException("Expected cross-manager denial.");
        }
        static async Task RefusedNativeAsync(Func<Task> action)
        {
            try { await action(); } catch (InvalidDataException) { return; }
            throw new InvalidDataException("Expected SQL outside the grammar to be refused.");
        }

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
