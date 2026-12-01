using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class ExtendedEvidenceChecks
{
    internal static async Task RunAsync(string apiConnection, string fixtureConnection)
    {
        await using var api = NpgsqlDataSource.Create(apiConnection);
        await using var fixture = NpgsqlDataSource.Create(fixtureConnection);
        var fixtureId = Guid.NewGuid().ToString("N");
        var snapshot = new EvidenceSnapshot(fixtureId, "fixture-org", EvidenceProjectionVersion.Current);
        await SeedAsync(fixture, snapshot);

        const string issuer = "https://orgpilot-evaluation.invalid";
        var senior = new VerifiedLogin(issuer, "senior");
        var team = new VerifiedLogin(issuer, "team");
        var identities = new ManagerIdentityResolver([
            new(issuer, senior.Subject, "M1"), new(issuer, team.Subject, "M2")
        ]);
        var gateway = new PostgreSqlScopedQuery(api);
        var queries = new AdHocEvidenceService(identities, new AccessPolicy(), gateway);
        var reports = new ReportEvidenceService(identities, new AccessPolicy(), gateway);
        var request = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, "ORG");
        const string sql = "SELECT scope_id, value FROM scoped_evidence.metrics WHERE measure = 'KPI'";
        var passed = 0;

        var read = await queries.ReadAsync(senior, snapshot, request, "fixture-question", sql, default);
        Check(read.Outcome == "available" && read.Rows.Count == 1 &&
              read.Rows[0].GetProperty("scope_id").GetString() == "ORG" &&
              read.Rows[0].GetProperty("value").GetDecimal() == 17m, "Ad-hoc read stays in the granted scope");
        var denied = await queries.ReadAsync(team, snapshot, request, "fixture-question", sql, default);
        Check(denied is { Outcome: "refused_out_of_scope", Rows.Count: 0 }, "Ad-hoc read rejects another manager's scope");
        var missing = await queries.ReadAsync(senior, snapshot, request, "fixture-question",
            "SELECT value FROM metrics WHERE measure = 'ABSENT'", default);
        Check(missing is { Outcome: "data_unavailable", Rows.Count: 0 }, "No matching data has the unavailable outcome");
        Check(AdHocEvidenceQuery.Parse("SELECT * FROM metrics", request.Resource) is null &&
              AdHocEvidenceQuery.Parse("SELECT member_id FROM metrics", request.Resource) is null &&
              AdHocEvidenceQuery.Parse("SELECT value FROM workload", request.Resource) is null &&
              AdHocEvidenceQuery.Parse("SELECT value FROM metrics WHERE scope_id = 'T1'", request.Resource) is null,
            "The validator rejects unapproved columns, relations and client-selected scope predicates");
        Check(AdHocEvidenceQuery.Parse("SELECT value FROM metrics; SELECT value FROM metrics", request.Resource) is null &&
              AdHocEvidenceQuery.Parse("SELECT value FROM metrics WHERE period = '2026-11-30'", request.Resource)?.Filter
                is DateOnly, "The validator accepts a typed date and rejects multiple statements");

        var reportId = $"{fixtureId}-report";
        var report = await reports.ReadAsync(senior, snapshot, "ORG", reportId, default);
        Check(report is { Outcome: "available", Evidence.Numbers.Count: 1 } &&
              report.Evidence.Numbers[0] is { ScopeId: "ORG", Value: 17m, SourceQueryId: "query-org" },
            "Report delivery retains proven in-scope evidence and omits the out-of-scope team result");
        Check((await reports.ReadAsync(team, snapshot, "T1", reportId, default)).Evidence is null,
            "Another manager cannot retrieve the stored report");
        Check((await reports.ReadAsync(senior, snapshot with { OrganizationVersion = "wrong" }, "ORG", reportId, default))
            .Evidence is null, "A report cannot cross organization versions");
        await using var unbound = api.CreateCommand("SELECT count(*) FROM report_evidence.read_scoped_report(@report)");
        unbound.Parameters.AddWithValue("report", reportId);
        Check((long?)await unbound.ExecuteScalarAsync() == 0, "The database report function requires a transaction-bound grant");

        await using var audit = fixture.CreateCommand("""
            SELECT count(*) FROM scoped_evidence.read_receipts
            WHERE (query_id = @query AND question_id = 'fixture-question' AND validated_sql = @sql)
                OR (query_id = @report AND resource = 'report-package' AND outcome = 'available'
                    AND result_hash ~ '^[0-9a-f]{64}$' AND trace_id ~ '^[0-9a-f]{32}$')
            """);
        audit.Parameters.AddWithValue("query", read.QueryId);
        audit.Parameters.AddWithValue("sql", sql);
        audit.Parameters.AddWithValue("report", report.QueryId);
        Check((long?)await audit.ExecuteScalarAsync() == 2, "Both reads record their expected lineage and audit fields");
        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");

        void Check(bool success, string name)
        {
            if (!success)
            {
                throw new InvalidOperationException(name);
            }

            passed++;
            Console.WriteLine($"PASS {name}");
        }
    }

    private static async Task SeedAsync(NpgsqlDataSource database, EvidenceSnapshot snapshot)
    {
        var organization = new OrganizationRevision(
            [new("ORG", null, "M1"), new("U1", "ORG", "M3")],
            [new("T1", "U1", "M2")], [new("M1", "ORG"), new("M2", "T1")], []);
        var scope = new { ManagerId = "M1", EntityId = "ORG", OrganizationVersion = snapshot.OrganizationVersion };
        var reportId = $"{snapshot.Id}-report";
        var evidenceId = $"{snapshot.Id}-evidence";
        var candidate = new
        {
            Id = reportId,
            EvidenceId = evidenceId,
            Scope = scope,
            Numbers = new[]
            {
                new { KpiId = "KPI", QueryId = "query-org", Value = 17m, Status = "available", Dimension = (string?)null },
                new { KpiId = "KPI", QueryId = "query-team", Value = 99m, Status = "available", Dimension = (string?)null }
            }
        };
        var evidence = new
        {
            Id = evidenceId,
            SnapshotId = snapshot.Id,
            Scope = scope,
            Versions = new { Organization = snapshot.OrganizationVersion },
            QueryIds = new[] { "query-org", "query-team" }
        };
        await using var seed = database.CreateCommand("""
            INSERT INTO scoped_evidence.projections
                (snapshot_id, policy_version, organization_version, cutoff, organization, content_hash)
            VALUES (@snapshot, @policy, @org, DATE '2026-11-30', @organization, 'fixture');
            INSERT INTO scoped_evidence.metric_points
                (snapshot_id, resource, scope_id, period, measure, value, source_query_id)
            VALUES (@snapshot, 'metrics', 'ORG', DATE '2026-11-30', 'KPI', 17, 'query-org'),
                   (@snapshot, 'metrics', 'T1', DATE '2026-11-30', 'KPI', 99, 'query-team');
            INSERT INTO report_evidence.daily_results
                ("Id", "SnapshotId", "PolicyVersion", "ReportDay", "Cutoff", "ContentHash", "TraceId")
            VALUES (@snapshot, @snapshot, @policy, 1, DATE '2026-11-30', 'fixture', repeat('1', 32));
            INSERT INTO report_evidence.internal_reports
                ("ResultId", "ManagerId", "ScopeId", "OrganizationVersion", "ReportId", "EvidenceId",
                 "Candidate", "Evidence", "TraceId")
            VALUES (@snapshot, 'M1', 'ORG', @org, @report, @evidence_id, @candidate, @evidence, repeat('1', 32));
            """);
        seed.Parameters.AddWithValue("snapshot", snapshot.Id);
        seed.Parameters.AddWithValue("policy", snapshot.PolicyVersion);
        seed.Parameters.AddWithValue("org", snapshot.OrganizationVersion);
        seed.Parameters.AddWithValue("report", reportId);
        seed.Parameters.AddWithValue("evidence_id", evidenceId);
        seed.Parameters.AddWithValue("organization", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(organization));
        seed.Parameters.AddWithValue("candidate", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(candidate));
        seed.Parameters.AddWithValue("evidence", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(evidence));
        await seed.ExecuteNonQueryAsync();
    }
}
