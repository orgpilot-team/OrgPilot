using System.Text.Json;
using Microsoft.Extensions.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class ManagerIdentityChecks
{
    internal static async Task RunAsync()
    {
        const string issuer = "https://evaluation.invalid";
        const string subject = "warehouse-demo";
        var configuration = new Dictionary<string, string?>
        {
            ["ManagerIdentity:Bindings:0:Issuer"] = issuer,
            ["ManagerIdentity:Bindings:0:Subject"] = subject,
            ["ManagerIdentity:Bindings:0:ManagerId"] = "M07"
        };
        var identities = ManagerIdentityConfiguration.Bind(new ConfigurationBuilder()
            .AddInMemoryCollection(configuration).Build());
        var snapshot = new EvidenceSnapshot("test-snapshot", "test-org", EvidenceProjectionVersion.Current);
        var projection = new EvidenceProjection(snapshot, new OrganizationRevision(
            [new("ORG", null, "M01"), new("U_OPS", "ORG", "M03"), new("U_SAL", "ORG", "M02"), new("U_SUP", "ORG", "M04")],
            [new("T_WH", "U_OPS", "M07"), new("T_CMP", "U_SUP", "M10")],
            [new("M01", "ORG"), new("M02", "U_SAL"), new("M03", "U_OPS"), new("M04", "U_SUP"), new("M07", "T_WH"),
                new("M10", "T_CMP")],
            [new("E08", "T_WH")]));
        var query = new QueryProbe(projection);
        var policy = new AccessPolicy();
        var service = new ScopedEvidenceService(identities, policy, query, new AuditService(new AuditProbe()));
        var login = new VerifiedLogin(issuer, subject);
        var workload = new EvidenceRequest(EvidenceResource.Workload, EvidencePurpose.ManageWorkload, "T_WH");
        var passes = 0;

        var ownTeam = await service.ReadAsync(login, snapshot, workload, default);
        Check(ownTeam.Outcome == "available" && query.LastGrant?.ManagerId == "M07" &&
            query.LastReceipt?.ManagerId == "M07", "The configured login reaches the policy and receipt as its mapped manager");

        var company = await service.ReadAsync(login, snapshot,
            new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, "ORG"), default);
        Check(company.Outcome == "refused_out_of_scope" && query.Reads == 1,
            "The pinned organization supplies the role and company-wide access is denied to the mapped supervisor");

        var projectionReads = query.ProjectionReads;
        foreach (var unknown in new VerifiedLogin?[] { null, new(issuer, "M07"), new("https://other.invalid", subject) })
        {
            var denied = await service.ReadAsync(unknown, snapshot, workload, default);
            Check(denied.Outcome == "refused_out_of_scope" && denied.Rows.Count == 0 &&
                query.ProjectionReads == projectionReads && query.LastReceipt?.ManagerId == "",
                "Unmapped or absent login is denied before reading evidence");
        }

        var empty = ManagerIdentityConfiguration.Bind(new ConfigurationBuilder().Build());
        Check(empty.Resolve(login) is null, "Empty configuration has no implicit manager binding");
        configuration["ManagerIdentity:Bindings:1:Issuer"] = issuer;
        configuration["ManagerIdentity:Bindings:1:Subject"] = subject;
        configuration["ManagerIdentity:Bindings:1:ManagerId"] = "M01";
        var rejected = false;
        try
        {
            ManagerIdentityConfiguration.Bind(new ConfigurationBuilder().AddInMemoryCollection(configuration).Build());
        }
        catch (InvalidOperationException exception) when (exception.Message.Contains("exactly one", StringComparison.Ordinal))
        {
            rejected = true;
        }

        Check(rejected, "Duplicate issuer and subject configuration is rejected");

        var senior = policy.DescribeDashboardAccess(new("M01"), projection);
        Check(senior is { Role: ManagementRole.SeniorManager, ScopeId: "ORG" } && senior.Snapshot == snapshot &&
            senior.ManagedScopeType == ManagedScopeType.Organization &&
            senior.VisibleScopes.SequenceEqual([new("ORG", null), new("U_OPS", "ORG"), new("U_SAL", "ORG"),
                new("U_SUP", "ORG")]),
            "Senior dashboard receives the organization and units through the approved read depth");
        var unit = policy.DescribeDashboardAccess(new("M03"), projection);
        Check(unit is { Role: ManagementRole.UnitManager, ScopeId: "U_OPS" } &&
            unit.ManagedScopeType == ManagedScopeType.Unit &&
            unit.VisibleScopes.SequenceEqual([new("T_WH", "U_OPS"), new("U_OPS", null)]),
            "Unit dashboard contains its own unit and team without sibling scopes or organization parent");
        var supervisor = (await identities.ResolveAsync(login, default))!;
        var team = policy.DescribeDashboardAccess(supervisor, projection);
        Check(team is { Role: ManagementRole.TeamSupervisor, ScopeId: "T_WH" } &&
            team.ManagedScopeType == ManagedScopeType.Team &&
            team.VisibleScopes.SequenceEqual([new("T_WH", null)]),
            "Supervisor dashboard contains only their assigned team");

        Check(policy.DescribeProductPageAccess(new("M01"), projection) is { State: "authorized",
            Capabilities: ["home", "dashboard", "assistant", "workflow-control"] },
            "Organization manager receives Workflow Control under the existing workflow policy");
        foreach (var managerId in new[] { "M02", "M07" })
        {
            Check(policy.DescribeProductPageAccess(new(managerId), projection) is { State: "authorized",
                Capabilities: ["home", "dashboard", "assistant"] },
                $"Manager {managerId} receives the common pages without Workflow Control");
        }

        Check(policy.DescribeProductPageAccess(supervisor, null) is
            { State: "unavailable", Capabilities: [], Dashboard: null },
            "A mapped manager without an authoritative projection receives no grants and an unavailable state");
        Check(policy.DescribeProductPageAccess(null, projection) is
            { State: "forbidden", Capabilities: [], Dashboard: null } &&
            policy.DescribeProductPageAccess(new("missing-manager"), projection) is
            { State: "forbidden", Capabilities: [], Dashboard: null },
            "An unbound or inactive manager receives no page capabilities");

        var nested = projection with
        {
            Organization = new OrganizationRevision(
                [.. projection.Organization.Units, new("U_NESTED", "U_OPS", "M05"), new("U_EMPTY", "ORG", "M06")],
                [.. projection.Organization.Teams, new("T_NESTED", "U_NESTED", "M08")],
                [.. projection.Organization.Managers, new("M05", "U_NESTED"), new("M06", "U_EMPTY"),
                    new("M08", "T_NESTED")],
                projection.Organization.Staff)
        };
        var nestedUnit = policy.DescribeDashboardAccess(new("M05"), nested);
        Check(nestedUnit is { ManagedScopeType: ManagedScopeType.Unit, ScopeId: "U_NESTED" } &&
            nestedUnit.VisibleScopes.SequenceEqual([new("T_NESTED", "U_NESTED"), new("U_NESTED", null)]),
            "An intermediate unit has the unit dashboard type and retains its authorized team");
        var emptyUnit = policy.DescribeDashboardAccess(new("M06"), nested);
        Check(emptyUnit is { ManagedScopeType: ManagedScopeType.Unit, ScopeId: "U_EMPTY" } &&
            emptyUnit.VisibleScopes.SequenceEqual([new("U_EMPTY", null)]),
            "A unit with no children has the unit dashboard type");

        var moved = projection with
        {
            Snapshot = snapshot with { Id = "new-snapshot", OrganizationVersion = "new-organization" },
            Organization = projection.Organization with
            {
                Managers = [new("M07", "T_CMP")],
                Teams = [new("T_WH", "U_OPS", "M10"), new("T_CMP", "U_SUP", "M07")]
            }
        };
        var reassigned = policy.DescribeDashboardAccess(supervisor, moved);
        Check(reassigned is { Role: ManagementRole.TeamSupervisor, ScopeId: "T_CMP" } &&
            reassigned.ManagedScopeType == ManagedScopeType.Team &&
            reassigned.Snapshot == moved.Snapshot && reassigned.VisibleScopes.SequenceEqual([new("T_CMP", null)]) &&
            policy.Authorize(supervisor, moved, workload) is null,
            "A changed assignment updates the dashboard context and denies the old team");

        var promoted = projection with
        {
            Snapshot = snapshot with { Id = "unit-snapshot", OrganizationVersion = "unit-organization" },
            Organization = projection.Organization with
            {
                Units = [new("ORG", null, "M01"), new("U_OPS", "ORG", "M07"), new("U_SUP", "ORG", "M04")],
                Teams = [new("T_WH", "U_OPS", "M03"), new("T_CMP", "U_SUP", "M10")],
                Managers = [new("M01", "ORG"), new("M07", "U_OPS"), new("M04", "U_SUP"), new("M03", "T_WH"),
                    new("M10", "T_CMP")]
            }
        };
        var reassignedUnit = policy.DescribeDashboardAccess(supervisor, promoted);
        Check(reassignedUnit is { Role: ManagementRole.UnitManager, ManagedScopeType: ManagedScopeType.Unit,
            ScopeId: "U_OPS" } && reassignedUnit.Snapshot == promoted.Snapshot &&
            reassignedUnit.VisibleScopes.SequenceEqual([new("T_WH", "U_OPS"), new("U_OPS", null)]) &&
            policy.Authorize(supervisor, promoted, workload) is null,
            "The same authenticated manager receives the new scope type and version after reassignment to a unit");

        var invalidAssignment = projection with
        {
            Organization = projection.Organization with { Managers = [new("M07", "T_CMP")] }
        };
        Check(policy.DescribeDashboardAccess(supervisor, invalidAssignment) is null &&
            policy.Authorize(supervisor, invalidAssignment, workload) is null,
            "An assignment to a scope managed by another actor produces no dashboard context or evidence grant");
        Check(policy.DescribeDashboardAccess(new("M07"), projection with
            { Snapshot = snapshot with { PolicyVersion = "unknown" } }) is null &&
            policy.DescribeDashboardAccess(new("missing-manager"), projection) is null,
            "An inactive manager or unknown policy produces no dashboard context");

        var catalogRow = new DashboardCatalogEntry("kpi-normal", "def-original", "Label", "unit", -1, "threshold",
            "day", "10", "20", "30", null, "available", "normal", "query-normal");
        var health = HomeHealthEvidence.FromCatalog([
            catalogRow,
            catalogRow with { KpiId = "kpi-warning", DefinitionId = "def-revised", ThresholdStatus = "warning" },
            catalogRow with { KpiId = "kpi-critical", Direction = 1, ThresholdStatus = "critical" },
            catalogRow with { KpiId = "kpi-info", Rule = "info" },
            catalogRow with { KpiId = "kpi-missing", ReferenceStatus = "missing" },
            catalogRow with { KpiId = "kpi-inactive", ThresholdStatus = null }
        ]);
        Check(health is { HealthyKpiCount: 1, WarningKpiCount: 1, CriticalKpiCount: 1, EvaluableKpiCount: 3,
            CatalogKpiCount: 6, ApplicableKpiCount: null, Score: 50m, Classification: "warning" },
            "Home health weights mixed classifications and keeps warning and critical counts separate.");
        Check(HomeHealthEvidence.FromCatalog([]) is
            { Availability: "unavailable", Score: null, Classification: "unavailable", EvaluableKpiCount: 0 },
            "An empty verified catalog cannot produce an organizational health score.");
        Check(HomeHealthEvidence.FromCatalog([catalogRow with { Rule = "info" }]) is
            { Availability: "unavailable", Score: null, Classification: "unavailable", EvaluableKpiCount: 0, CatalogKpiCount: 1 },
            "An informational catalog entry contributes to coverage only.");
        CheckScore(0, 0, 1, 0m, "critical");
        CheckScore(0, 1, 0, 50m, "warning");
        CheckScore(4, 0, 1, 80m, "healthy");
        CheckScore(1, 0, 0, 100m, "healthy");
        CheckScore(4999, 1, 5000, 49.995m, "critical");
        CheckScore(7999, 1, 2000, 79.995m, "warning");
        Console.WriteLine($"Passed: {passes}, Failed: 0, Skipped: 0");

        void CheckScore(int healthy, int warning, int critical, decimal score, string classification)
        {
            var catalog = Enumerable.Range(0, healthy + warning + critical).Select(index => catalogRow with
            {
                KpiId = $"kpi-{index}",
                ThresholdStatus = index < healthy ? "normal" : index < healthy + warning ? "warning" : "critical"
            }).ToArray();
            var evidence = HomeHealthEvidence.FromCatalog(catalog);
            Check(evidence.Score == score && evidence.Classification == classification &&
                evidence.WarningKpiCount == warning && evidence.CriticalKpiCount == critical,
                $"Home health classifies the exact score {score} as {classification}.");
        }

        void Check(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidOperationException(name);
            }

            passes++;
            Console.WriteLine($"PASS {name}");
        }
    }

    private sealed class QueryProbe(EvidenceProjection projection) : IScopedQueryPort
    {
        internal int ProjectionReads { get; private set; }
        internal int Reads { get; private set; }
        internal EvidenceGrant? LastGrant { get; private set; }
        internal EvidenceReadReceipt? LastReceipt { get; private set; }

        public Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken)
        {
            ProjectionReads++;
            return Task.FromResult<EvidenceProjection?>(projection);
        }

        public Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken)
        {
            LastGrant = grant;
            Reads++;
            return Task.FromResult<IReadOnlyList<JsonElement>>([JsonSerializer.SerializeToElement(new { open_tasks = 1 })]);
        }

        public Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken)
        {
            LastReceipt = receipt;
            return Task.CompletedTask;
        }
    }
}
