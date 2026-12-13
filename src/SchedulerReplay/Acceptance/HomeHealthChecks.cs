using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.RunControl;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.Acceptance;

internal static class HomeHealthChecks
{
    internal static async Task RunAsync(NpgsqlDataSource api, NpgsqlDataSource fixture, IProtectedFileArchive archive,
        string dataset, ProductDashboardService dashboard, DecisionActor actor, Action<bool, string> check)
    {
        var sources = await SnapshotInputReferences.PinAsync(dataset, archive);
        var resolver = new ReplayOrganization(archive);
        var token = CancellationToken.None;
        var baseline = await resolver.ResolveAsync(sources, ConfigurationVersionReader.Select(74, []), 73, token);
        var revised = await resolver.ResolveAsync(sources, ConfigurationVersionReader.Select(75, []), 75, token);
        var change = new ConfigurationCandidate("home-marketplace-revision", CandidateKind.Organization, "ORG",
            74, 75, "M01", "home-in05-fixture", JsonSerializer.Serialize(revised));
        var before = await ResolveProjectionAsync(74, 73);
        var after = await ResolveProjectionAsync(75, 74);
        await SeedAsync(fixture, before, new(2026, 10, 3), 74, sources);
        await SeedAsync(fixture, after, new(2026, 10, 4), 75, sources);
        await SeedTeamHealthAsync(fixture, after.Snapshot.Id);

        var senior = actor with { Id = "M01", Organization = after.Organization,
            OrganizationVersion = after.Snapshot.OrganizationVersion };
        var beforeHealth = await dashboard.ReadHomeHealthAsync(senior, before, token);
        var afterHealth = await dashboard.ReadHomeHealthAsync(senior, after, token);
        check(before.Organization.Teams.SequenceEqual(baseline.Teams) && beforeHealth is { Nodes.Count: 10 } &&
            beforeHealth.Snapshot == before.Snapshot && beforeHealth.Nodes.All(node => node.Id != "T_MKT"),
            "Home health reads ten nodes from the Snapshot before the Marketplace revision.");
        check(afterHealth is { Nodes.Count: 11 } && afterHealth.Snapshot == after.Snapshot &&
            after.Organization.Teams.Single(team => team.Id == "T_MKT").ManagerId == "M11" &&
            afterHealth.Nodes.Single(node => node.Id == "T_MKT") is
                { ParentId: "U_SAL", DisplayName: "تیم مارکت‌پلیس",
                    Evidence: { Availability: "unavailable", Score: null, EvaluableKpiCount: 0 } } &&
            afterHealth.Nodes.Single(node => node.Id == "ORG").DisplayName == "آرکا (کل سازمان)",
            "The active Marketplace node and its pinned Persian label load without inventing a score.");
        check(afterHealth!.Nodes.Single(node => node.Id == "T_WH").Evidence is
                { Score: 0m, Classification: "critical", CriticalKpiCount: 1 } &&
            await dashboard.ReadCatalogAsync(senior, after, "T_WH", token) is null,
            "Senior can read a verified team health summary and is denied the team's BI catalog.");
        var unit = await dashboard.ReadHomeHealthAsync(senior with { Id = "M02", ScopeId = "U_SAL" }, after, token);
        check(unit is { Nodes.Count: 4 } &&
            unit.Nodes.Single(node => node.ParentId is null) is { Id: "U_SAL", DisplayName: "واحد فروش" } &&
            unit.Nodes.Where(node => node.Id != "U_SAL").All(node => node.ParentId == "U_SAL") &&
            unit.Nodes.Any(node => node.Id == "T_MKT"),
            "Unit Manager health is limited to the assigned unit and its descendants.");
        var team = await dashboard.ReadHomeHealthAsync(senior with { Id = "M11", ScopeId = "T_MKT" }, after, token);
        check(team is { Nodes: [{ Id: "T_MKT", ParentId: null }] } &&
            await dashboard.ReadHomeHealthAsync(senior with { Id = "M11", ScopeId = "T_MKT" }, before, token) is null,
            "Team Supervisor health contains only the assigned team and requires an active pinned assignment.");
        var removed = senior with { Organization = before.Organization, OrganizationVersion = "home-after-removal" };
        check(await dashboard.ReadHomeHealthAsync(removed, after, token) is { Nodes.Count: 10 } retained &&
            retained.Nodes.All(node => node.Id != "T_MKT"),
            "Historical Home health excludes a team missing from the current authorized hierarchy.");

        await using var connection = await api.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.request_grants
                (snapshot_id, policy_version, organization_version, manager_id, resource, purpose, scope_id)
            VALUES (@snapshot, @policy, @organization, 'M01', 'home-health', 'monitor-performance', 'T_WH');
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", after.Snapshot.Id);
        command.Parameters.AddWithValue("policy", after.Snapshot.PolicyVersion);
        command.Parameters.AddWithValue("organization", after.Snapshot.OrganizationVersion);
        await command.ExecuteNonQueryAsync();
        command.CommandText = """
            SELECT EXISTS (SELECT 1 FROM kpi.read_scoped_home_health(@snapshot,'T_WH') WHERE critical = 1)
                AND NOT EXISTS (SELECT 1 FROM kpi.read_scoped_home_health(@snapshot,'T_MKT'))
                AND NOT EXISTS (SELECT 1 FROM kpi.read_scoped_dashboard_catalog(@snapshot,'T_WH'))
                AND NOT EXISTS (SELECT 1 FROM kpi.read_scoped_report_definition('home-team-run'))
                AND NOT has_function_privilege('kpi.read_verified_kpi_definition(text)', 'EXECUTE')
            """;
        check(await command.ExecuteScalarAsync() is true,
            "A Home health database grant cannot read another scope, the BI catalog, or a verified KPI definition.");
        await transaction.RollbackAsync();
        command.Transaction = null;
        command.CommandText = "SELECT NOT EXISTS (SELECT 1 FROM kpi.read_scoped_home_health(@snapshot,'T_WH'))";
        check(await command.ExecuteScalarAsync() is true, "Home health reads require an active transaction grant.");

        async Task<EvidenceProjection> ResolveProjectionAsync(int reportDay, int cutoffDay)
        {
            var active = ConfigurationVersionReader.Select(reportDay, [change]);
            var organization = await resolver.ResolveAsync(sources, active, cutoffDay, token);
            return new(new($"home-day-{reportDay}", ConfigurationVersionReader.References(active).OrganizationRevisionId
                ?? sources.OrganizationHash(), EvidenceProjectionVersion.Current), organization);
        }
    }

    private static async Task SeedAsync(NpgsqlDataSource database, EvidenceProjection projection, DateOnly cutoff,
        int day, SnapshotInputReferences sources)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO snapshots.snapshots ("Id","ReportDay","Payload","TraceId")
            VALUES (@snapshot,@day,@payload,repeat('1',32));
            INSERT INTO scoped_evidence.projections
                (snapshot_id, policy_version, organization_version, cutoff, organization, content_hash)
            VALUES (@snapshot,@policy,@version,@cutoff,@organization,'home-health-fixture');
            """);
        command.Parameters.AddWithValue("snapshot", projection.Snapshot.Id);
        command.Parameters.AddWithValue("day", day);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(new
        {
            Cutoff = cutoff,
            Versions = new { Sources = sources, KpiVersions = new[] { new { DefinitionId = "home-team-def", KpiId = "HOME_TEAM" } } }
        }));
        command.Parameters.AddWithValue("policy", projection.Snapshot.PolicyVersion);
        command.Parameters.AddWithValue("version", projection.Snapshot.OrganizationVersion);
        command.Parameters.AddWithValue("cutoff", cutoff);
        command.Parameters.AddWithValue("organization", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(projection.Organization));
        await command.ExecuteNonQueryAsync();
    }

    private static async Task SeedTeamHealthAsync(NpgsqlDataSource database, string snapshot)
    {
        await using var command = database.CreateCommand("""
            INSERT INTO kpi.definitions
                ("Id","KpiId","EntityId","Name","Unit","Direction","Rule","Target","Warn","Crit","EscalateAfterDays",
                 "Owner","ReferenceSql","PostgreSql","Dependencies","Window","DictionaryHash","Precision")
            VALUES ('home-team-def','HOME_TEAM','T_WH','Fixture team KPI','count',1,'threshold',20,18,15,0,'M07',
                'SELECT 1','SELECT 1',ARRAY[]::text[],0,'home-health-fixture',0);
            INSERT INTO kpi.parity_receipts
                ("Id","DefinitionId","TraceId","SnapshotId","ProjectionHash","ReferenceSqlHash","PostgreSqlHash",
                 "ReferenceCount","ProductCount","Passed","Differences","ReferenceResultHash","ProductResultHash")
            VALUES ('home-team-parity','home-team-def',repeat('1',32),@snapshot,'fixture',@sql_hash,@sql_hash,
                1,1,true,ARRAY[]::text[],'fixture','fixture');
            INSERT INTO kpi.query_runs
                ("Id","SnapshotId","DefinitionId","TraceId","KpiId","Unit","Precision","ProjectionHash","Sql","ResultHash")
            VALUES ('home-team-run',@snapshot,'home-team-def',repeat('1',32),'HOME_TEAM','count',0,'fixture',
                'SELECT 1','fixture');
            INSERT INTO kpi.query_points ("QueryId","Ordinal","Date","Dimension","Value","Status")
            VALUES ('home-team-run',0,DATE '2026-10-04',NULL,12,'available');
            INSERT INTO kpi.report_query_checks (query_id,result_hash,trace_id)
            VALUES ('home-team-run','fixture',repeat('1',32));
            """);
        command.Parameters.AddWithValue("snapshot", snapshot);
        command.Parameters.AddWithValue("sql_hash", ConfigurationFingerprint.Of("SELECT 1"));
        await command.ExecuteNonQueryAsync();
    }
}
