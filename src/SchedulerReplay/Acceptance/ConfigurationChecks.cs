using Microsoft.EntityFrameworkCore;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

// Explicitly invoked acceptance fixture. All candidate/approval writes are rolled back,
// and the fixture authority is never registered in the Backend API.
internal static class ConfigurationChecks
{
    public static async Task<ConfigurationVersionReferences> RunAsync(ConfigurationDbContext db, string connection, int day,
        KpiDefinition definition, ParityReceipt receipt, IKpiRegistry registry)
    {
        const string actor = "configuration-acceptance-fixture";
        await using var transaction = await db.Database.BeginTransactionAsync();
        var service = new ConfigurationService(new ConfigurationStore(db), new FixtureAuthority(actor),
            new ConfigurationValidator(new PostgreSqlKpiCatalog(connection)));
        void Require(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidDataException("Configuration check failed: " + name);
            }

            Console.WriteLine("PASS " + name);
        }
        var initial = await service.ResolveAsync(day);
        var initialTomorrow = await service.ResolveAsync(day + 1);
        var command = "configuration-acceptance:" + Guid.NewGuid().ToString("N");
        var kpi = await service.SubmitAsync(CandidateKind.KpiDefinition, definition.KpiId, day, actor,
            command + ":kpi", new KpiChange(definition.KpiId, definition.Id, receipt.Id));
        var same = await service.SubmitAsync(CandidateKind.KpiDefinition, definition.KpiId, day, actor,
            command + ":kpi", new KpiChange(definition.KpiId, definition.Id, receipt.Id));
        Require(same.Id == kpi.Id, "Configuration command is idempotent");
        var org = await service.SubmitAsync(CandidateKind.Organization, "ORG", day, actor, command + ":org",
            new OrganizationRevision([new("ORG", null, "M01")], [], [new("M01", "ORG")], []));
        var priority = await service.SubmitAsync(CandidateKind.ManagerPriority, "M01", day, actor,
            command + ":priority", new ManagerPriority("M01", [definition.KpiId]));
        Require((await service.ResolveAsync(day + 1)).Version == initialTomorrow.Version,
            "Unapproved candidates do not activate");
        // A second otherwise-authorized principal must not confirm someone else's exact proposal.
        var otherActor = actor + "-other";
        var otherService = new ConfigurationService(new ConfigurationStore(db), new FixtureAuthority(otherActor),
            new ConfigurationValidator(new PostgreSqlKpiCatalog(connection)));
        var otherRejected = false;
        try
        {
            await otherService.ApproveAsync(priority.Id, otherActor, day);
        }
        catch (UnauthorizedAccessException)
        {
            otherRejected = true;
        }
        Require(otherRejected && !(await service.ResolveAsync(day + 1)).CandidateIds().Contains(priority.Id),
            "A different manager cannot confirm or activate another manager's proposal");
        foreach (var candidate in new[] { kpi, org, priority })
        {
            await service.ApproveAsync(candidate.Id, actor, day);
        }

        Require((await service.ResolveAsync(day)).Version == initial.Version, "No same-day activation");
        var tomorrow = ConfigurationVersionReader.References(await service.ResolveAsync(day + 1));
        Require(tomorrow.CandidateIds.Contains(kpi.Id) && tomorrow.OrganizationRevisionId == org.Id &&
            tomorrow.ManagerPriorities.Any(p => p.CandidateId == priority.Id), "Approved revisions activate at D+1");

        var invalid = await service.SubmitAsync(CandidateKind.KpiDefinition, definition.KpiId, day, actor,
            command + ":invalid", new KpiChange(definition.KpiId, definition.Id, new string('0', 64)));
        var rejected = false;
        try
        {
            await service.ApproveAsync(invalid.Id, actor, day);
        }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected && !(await service.ResolveAsync(day + 1)).CandidateIds().Contains(invalid.Id),
            "KPI without a passing receipt remains inactive");
        var malformed = await service.SubmitAsync(CandidateKind.Organization, "ORG", day, actor,
            command + ":invalid-org", new OrganizationRevision([], [], [], []));
        rejected = false;
        try
        {
            await service.ApproveAsync(malformed.Id, actor, day);
        }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected && (await service.ResolveAsync(day + 1)).Version == tomorrow.Version,
            "Invalid organization leaves active configuration unchanged");
        var legacy = new OrganizationRevision([new("ORG", null, "M01"), new("U1", "ORG", "M02")],
            [new("T1", "U1", "M03")], [new("M01", "ORG"), new("M02", "U1"), new("M03", "T1")], []);
        Require(OrganizationHierarchy.HasValidLevels(legacy) &&
            OrganizationHierarchy.Levels(legacy).Select(level => level.Id).SequenceEqual(["organization", "unit", "team"]),
            "Legacy organization resolves the three configured MVP defaults without rewriting it.");
        var expanded = new OrganizationRevision(
            [new("ORG", null, "M01"), new("R1", "ORG", "M04") { LevelId = "region" }, new("U1", "R1", "M02")],
            [new("T1", "U1", "M03")],
            [new("M01", "ORG"), new("M04", "R1"), new("M02", "U1"), new("M03", "T1")], [])
        {
            LevelDefinitions = [new("organization", "سازمان", 0), new("region", "منطقه", 1),
                new("unit", "واحد", 2), new("team", "تیم", 3)]
        };
        Require(OrganizationHierarchy.HasValidLevels(expanded) &&
            OrganizationHierarchy.Nodes(expanded).Single(node => node.Id == "U1").ParentId == "R1" &&
            OrganizationHierarchy.Nodes(expanded).Single(node => node.Id == "R1").LevelId == "region",
            "An additional intermediate level and a deeper hierarchy require no new schema or presentation kind.");
        var projection = new EvidenceProjection(new("fixture-snapshot", "fixture-organization",
            EvidenceProjectionVersion.Current), expanded);
        var policy = new AccessPolicy();
        var senior = policy.DescribeDashboardAccess(new("M01"), projection);
        var region = policy.DescribeDashboardAccess(new("M04"), projection);
        Require(senior?.OrganizationHierarchy is { ManagedLevelId: "organization", PresentationClassification: "root" } &&
            region?.OrganizationHierarchy is { ManagedLevelId: "region", PresentationClassification: "intermediate" } &&
            region.Role == ManagementRole.UnitManager &&
            policy.Authorize(new("M04"), projection,
                new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, "U1")) is null,
            "Level identity and Dashboard composition are separate from role and do not enlarge the evaluation grant.");
        var invalidLevel = expanded with
        {
            Units = expanded.Units.Select(unit => unit.Id == "R1" ? unit with { LevelId = "unknown" } : unit).ToArray()
        };
        Require(!OrganizationHierarchy.HasValidLevels(invalidLevel),
            "An assignment to an undefined level is rejected.");
        var expandedCandidate = org with { PayloadJson = System.Text.Json.JsonSerializer.Serialize(expanded) };
        var invalidCandidate = org with { PayloadJson = System.Text.Json.JsonSerializer.Serialize(invalidLevel) };
        var validator = new ConfigurationValidator(new PostgreSqlKpiCatalog(connection));
        Require(!string.IsNullOrWhiteSpace(await validator.ValidateAsync(expandedCandidate, default)),
            "The existing configuration approval validator accepts a valid extensible organization.");
        rejected = false;
        try { await validator.ValidateAsync(invalidCandidate, default); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected, "The configuration validator rejects an undefined organizational level.");
        await transaction.RollbackAsync();

        // Registry registration is append-only and independent of the rolled-back configuration
        // fixture. The disposable CI database retains the inactive derivative; no receipt is minted.
        return await CheckOperationalThresholdAsync(db, connection, definition, receipt, registry, day);

    }

    private static async Task<ConfigurationVersionReferences> CheckOperationalThresholdAsync(ConfigurationDbContext db, string connection,
        KpiDefinition definition, ParityReceipt receipt, IKpiRegistry registry, int day)
    {
        var catalog = new PostgreSqlKpiCatalog(connection);
        var thresholds = new PostgreSqlThresholdRegistry(connection, catalog);
        var target = (definition.Target ?? definition.Warn ?? 0m) + definition.Direction * 0.125m;
        var request = new OperationalThresholdRequest(definition.Id, receipt.Id, definition.KpiId,
            definition.EntityId, target, definition.Warn);
        var preview = await thresholds.PreviewAsync(request);
        var repeated = await thresholds.PreviewAsync(request);
        Check(preview == repeated && preview.DefinitionId != definition.Id &&
            preview.Target == target && preview.Warn == definition.Warn && preview.Crit == definition.Crit,
            "Runtime threshold preview is deterministic, changes only allowed metadata, and retains the base");
        await RefuseAsync(() => thresholds.PreviewAsync(request with { EntityId = "other-scope" }));
        await RefuseAsync(() => thresholds.PreviewAsync(request with { BaseReceiptId = new string('0', 64) }));
        await RefuseAsync(() => thresholds.PreviewAsync(request with { Target = definition.Target }));
        if (definition.Crit is { } critical)
        {
            await RefuseAsync(() => thresholds.PreviewAsync(request with
            {
                Warn = critical - definition.Direction,
                Target = target
            }));
        }
        var confirmedMismatch = false;
        try
        {
            await thresholds.RegisterAsync(request, new string('0', 64));
        }
        catch (InvalidOperationException)
        {
            confirmedMismatch = true;
        }
        Check(confirmedMismatch, "Only the exact preview may be registered");
        var registered = await thresholds.RegisterAsync(request, preview.DefinitionId);
        Check(registered == preview && await thresholds.RegisterAsync(request, preview.DefinitionId) == preview,
            "Registration is idempotent and uses the exact confirmed threshold preview");
        var restored = await registry.ReadAsync(preview.DefinitionId);
        var expected = definition with { Id = preview.DefinitionId, Target = preview.Target, Warn = preview.Warn };
        Check(restored.Target == target && restored.Warn == definition.Warn &&
            OrgPilot.BackgroundWorker.Modules.Intake.IntakeFingerprint.Of(restored with { Id = "" }) == preview.DefinitionId &&
            System.Text.Json.JsonSerializer.Serialize(restored) == System.Text.Json.JsonSerializer.Serialize(expected),
            "The Worker restores the registered canonical definition with unchanged SQL, ownership and other metadata");
        // A manager entering the same warning with a different scale must not change its
        // identity. The normalized changed target is already represented in the preview.
        var scaled = await thresholds.PreviewAsync(request with
        {
            Target = decimal.Parse(target.ToString("F6", System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.CultureInfo.InvariantCulture)
        });
        Check(scaled == preview, "Equivalent decimal input produces the same immutable version");
        Check(await catalog.FindEligibleAsync(preview.DefinitionId, null) is null,
            "A metadata derivative never fabricates evaluation parity eligibility");

        var proof = new OperationalThresholdProof(definition.Id, receipt.Id, definition.EntityId);
        var eligible = await catalog.FindOperationalEligibleAsync(preview.DefinitionId, proof);
        Check(eligible is not null && eligible.Target == target && eligible.Warn == definition.Warn &&
            eligible.Crit == definition.Crit && eligible.EntityId == definition.EntityId,
            "Product eligibility inherits only the exact certified SQL and preserves threshold metadata");
        Check(await catalog.FindOperationalEligibleAsync(preview.DefinitionId, proof with { EntityId = "other" }) is null,
            "A product derivative cannot inherit eligibility across scopes");
        Check(await catalog.FindOperationalEligibleAsync(preview.DefinitionId,
            proof with { CertifiedReceiptId = new string('0', 64) }) is null,
            "A derivative requires the exact certified receipt");

        // Use the same shared Configuration Service and production validator. Keep activation
        // in an isolated rolled-back fixture; the product registry remains append-only.
        ConfigurationVersionReferences activated;
        await using (var activation = await db.Database.BeginTransactionAsync())
        {
            const string actor = "threshold-activation-fixture";
            var service = new ConfigurationService(new ConfigurationStore(db), new FixtureAuthority(actor),
                new ConfigurationValidator(catalog));
            var activationCommand = ProductThresholdChange.CommandPrefix + Guid.NewGuid().ToString("N");
            var payload = new ProductThresholdChange(definition.KpiId, preview.DefinitionId, definition.Id,
                proof, target, definition.Warn, "fixture-organization", "fixture-base", EvidenceProjectionVersion.Current);
            var before = await service.ResolveAsync(day);
            var proposal = await service.SubmitAsync(CandidateKind.KpiDefinition, definition.KpiId, day,
                actor, activationCommand, payload);
            Check(!(await service.ResolveAsync(day + 1)).CandidateIds().Contains(proposal.Id),
                "Unconfirmed threshold derivative does not activate");
            await service.ApproveAsync(proposal.Id, actor, day);
            Check((await service.ResolveAsync(day)).Version == before.Version,
                "Threshold approval cannot alter current-day configuration");
            var next = ConfigurationVersionReader.References(await service.ResolveAsync(day + 1));
            activated = next;
            var pinned = next.KpiVersions.Single(row => row.KpiId == definition.KpiId);
            Check(pinned.DefinitionId == preview.DefinitionId && pinned.ThresholdProof == proof,
                "D+1 configuration carries the certified proof with the exact new definition");
            var malformed = await service.SubmitAsync(CandidateKind.KpiDefinition, definition.KpiId, day,
                actor, activationCommand + ":bad", payload with { ThresholdProof = proof with { EntityId = "other" } });
            var refused = false;
            try { await service.ApproveAsync(malformed.Id, actor, day); }
            catch (InvalidDataException) { refused = true; }
            Check(refused && !(await service.ResolveAsync(day + 1)).CandidateIds().Contains(malformed.Id),
                "Configuration approval refuses a forged operational proof");
            // A genuinely registered product-native aggregate has its own validation reference.
            // This fixture approval uses the same validator and returns the actual pinned references.
            var nativeRegistry = new PostgreSqlManagedKpiRegistry(connection, catalog);
            var nativeDraft = new ManagedKpiDraft("P_NATIVE_SESSIONS", "ORG", "Native sessions", "count",
                "SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date", 1, 20m, 18m, 15m, 2, 0);
            var native = await nativeRegistry.PreviewAsync(nativeDraft, actor, null, null, default);
            await nativeRegistry.RegisterAsync(native, default);
            var nativeCandidate = await service.SubmitAsync(CandidateKind.KpiDefinition, nativeDraft.KpiId,
                day, actor, ProductManagedKpiChange.Prefix + Guid.NewGuid().ToString("N"),
                new ProductManagedKpiChange(nativeDraft.KpiId, native.Definition.Id, native.Proof, nativeDraft,
                    null, null, null, null, "fixture-organization", EvidenceProjectionVersion.Current));
            await service.ApproveAsync(nativeCandidate.Id, actor, day);
            activated = ConfigurationVersionReader.References(await service.ResolveAsync(day + 1));
            Check(activated.KpiVersions.Any(v => v.KpiId == nativeDraft.KpiId && v.DefinitionId == native.Definition.Id &&
                v.ThresholdProof == native.Proof), "Native registry proof is pinned by approved product configuration");
            Check(await catalog.FindEligibleAsync(native.Definition.Id, null) is null,
                "Native registration is never evaluation parity");
            await activation.RollbackAsync();
        }

        // Test the real restricted database operation, not merely the C# guard.
        await using var source = Npgsql.NpgsqlDataSource.Create(connection);
        await using var command = source.CreateCommand("""
            SELECT kpi.register_operational_threshold(@base, @receipt, @payload)
            """);
        command.Parameters.AddWithValue("base", definition.Id);
        command.Parameters.AddWithValue("receipt", receipt.Id);
        command.Parameters.AddWithValue("payload", System.Text.Json.JsonSerializer.Serialize(expected with
        {
            Id = "",
            Crit = (definition.Crit ?? 0m) + 1m
        }));
        var protectedRejected = false;
        try
        {
            await command.ExecuteScalarAsync();
        }
        catch (Npgsql.PostgresException exception) when (exception.SqlState == "22023")
        {
            protectedRejected = true;
        }
        Check(protectedRejected, "The database registration boundary refuses a protected critical threshold change");
        await using var grants = source.CreateCommand("""
            SELECT NOT has_table_privilege('orgpilot_api', 'kpi.definitions', 'INSERT,UPDATE,DELETE,TRUNCATE')
                AND NOT has_table_privilege('orgpilot_api', 'kpi.parity_receipts', 'INSERT,UPDATE,DELETE,TRUNCATE')
                AND has_function_privilege('orgpilot_api',
                    'kpi.register_operational_threshold(text,text,text)', 'EXECUTE')
                AND NOT has_function_privilege('orgpilot_agent_runtime',
                    'kpi.register_operational_threshold(text,text,text)', 'EXECUTE')
            """);
        Check(await grants.ExecuteScalarAsync() is true, "Threshold registration does not grant raw registry writes");
        return activated;

        static async Task RefuseAsync(Func<Task<OperationalThresholdPreview>> operation)
        {
            try
            {
                await operation();
            }
            catch (InvalidDataException)
            {
                return;
            }

            throw new InvalidDataException("Invalid threshold proposal was not refused.");
        }

        static void Check(bool success, string label)
        {
            if (!success)
            {
                throw new InvalidDataException("Operational threshold registration check failed: " + label);
            }

            Console.WriteLine("PASS " + label);
        }
    }

    private static IEnumerable<string> CandidateIds(this ActiveConfiguration active) => active.Candidates.Select(c => c.Id);

    private sealed class FixtureAuthority(string actor) : IConfigurationAuthority
    {
        public Task DemandAsync(string actorId, CandidateKind kind, string key, CancellationToken cancellationToken) =>
            actorId == actor ? Task.CompletedTask : throw new UnauthorizedAccessException("Not the fixture principal.");
    }
}
