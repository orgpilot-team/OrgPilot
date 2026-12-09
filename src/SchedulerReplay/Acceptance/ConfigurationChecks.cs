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
    public static async Task RunAsync(ConfigurationDbContext db, string connection, int day,
        KpiDefinition definition, ParityReceipt receipt)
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
    }

    private static IEnumerable<string> CandidateIds(this ActiveConfiguration active) => active.Candidates.Select(c => c.Id);

    private sealed class FixtureAuthority(string actor) : IConfigurationAuthority
    {
        public Task DemandAsync(string actorId, CandidateKind kind, string key, CancellationToken cancellationToken) =>
            actorId == actor ? Task.CompletedTask : throw new UnauthorizedAccessException("Not the fixture principal.");
    }
}
