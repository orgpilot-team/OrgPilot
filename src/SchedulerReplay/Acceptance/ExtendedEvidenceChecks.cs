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
        var channel = await queries.ReadAsync(senior, snapshot, request, "fixture-channel",
            "SELECT period, dimension_value, value FROM metric_history WHERE dimension_type = 'channel'", default);
        Check(channel.Outcome == "available" &&
            channel.Rows.Select(row => (row.GetProperty("dimension_value").GetString(), row.GetProperty("value").GetDecimal()))
                .SequenceEqual([("web", 11m)]), "Historical drill retains only the manager's authorized channel results");

        var reportId = $"{fixtureId}-report";
        var report = await reports.ReadAsync(senior, snapshot, "ORG", reportId, default);
        Check(report is { Outcome: "available", Evidence.Numbers.Count: 2 } &&
              report.Evidence.Numbers[0] is { ScopeId: "ORG", Value: 17m, SourceQueryId: "query-org" } &&
              report.Evidence.Numbers[1] is { ScopeId: "ORG", Value: 11m, DimensionValue: "web" },
            "Report delivery retains proven in-scope evidence and omits the out-of-scope team result");
        Check((await reports.ReadAsync(team, snapshot, "T1", reportId, default)).Evidence is null,
            "Another manager cannot retrieve the stored report");
        Check((await reports.ReadAsync(senior, snapshot with { OrganizationVersion = "wrong" }, "ORG", reportId, default))
            .Evidence is null, "A report cannot cross organization versions");
        Check(report.Evidence?.Workflows is [{ ObservationId: "fixture-observation", Result: var workflow }] &&
              workflow.GetProperty("workflow_id").GetString() == "WF1" &&
              !workflow.TryGetProperty("owner_id", out _),
            "Report workflow lineage resolves to the authorized aggregate without exposing staff fields");
        await using var unbound = api.CreateCommand("SELECT count(*) FROM report_evidence.read_scoped_report(@report)");
        unbound.Parameters.AddWithValue("report", reportId);
        Check((long?)await unbound.ExecuteScalarAsync() == 0, "The database report function requires a transaction-bound grant");
        var projection = await gateway.ReadProjectionAsync(snapshot.Id, default)
            ?? throw new InvalidOperationException("The fixture projection is missing.");
        var reportGrant = new AccessPolicy().AuthorizeReport(new("M1"), projection, "ORG")
            ?? throw new InvalidOperationException("The fixture report grant is missing.");
        Check((await gateway.ReadWorkflowReferencesAsync(reportGrant, reportId, default)).Count == 0,
            "The database rejects a report grant when workflow references require a workflow-purpose grant");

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
                new { KpiId = "KPI", QueryId = "query-team", Value = 99m, Status = "available", Dimension = (string?)null },
                new { KpiId = "KPI", QueryId = "query-channel", Value = 11m, Status = "available", Dimension = (string?)"web" }
            }
        };
        var evidence = new
        {
            Id = evidenceId,
            SnapshotId = snapshot.Id,
            Scope = scope,
            Versions = new { Organization = snapshot.OrganizationVersion },
            QueryIds = new[] { "query-org", "query-team", "query-channel" },
            WorkflowObservationIds = new[] { "fixture-observation" }
        };
        await using var seed = database.CreateCommand("""
            INSERT INTO snapshots.snapshots ("Id", "ReportDay", "Payload", "TraceId")
            VALUES (@snapshot, 1, '{}'::jsonb, repeat('1', 32));
            INSERT INTO scoped_evidence.projections
                (snapshot_id, policy_version, organization_version, cutoff, organization, content_hash)
            VALUES (@snapshot, @policy, @org, DATE '2026-11-30', @organization, 'fixture');
            INSERT INTO scoped_evidence.metric_points
                (snapshot_id, resource, scope_id, period, measure, value, source_query_id)
            VALUES (@snapshot, 'metrics', 'ORG', DATE '2026-11-30', 'KPI', 17, 'query-org'),
                   (@snapshot, 'metrics', 'T1', DATE '2026-11-30', 'KPI', 99, 'query-team');
            INSERT INTO scoped_evidence.metric_history_manifests (snapshot_id, content_hash)
            VALUES (@snapshot, 'fixture');
            INSERT INTO scoped_evidence.metric_history_points
                (snapshot_id, scope_id, period, measure, dimension_type, dimension_value, value, source_query_id)
            VALUES (@snapshot, 'ORG', DATE '2026-11-30', 'KPI', 'channel', 'web', 11, 'query-channel'),
                   (@snapshot, 'T1', DATE '2026-11-30', 'KPI', 'channel', 'team-channel', 33, 'query-team');
            INSERT INTO report_evidence.daily_results
                ("Id", "SnapshotId", "PolicyVersion", "ReportDay", "Cutoff", "ContentHash", "TraceId")
            VALUES (@snapshot, @snapshot, @policy, 1, DATE '2026-11-30', 'fixture', repeat('1', 32));
            INSERT INTO report_evidence.internal_reports
                ("ResultId", "ManagerId", "ScopeId", "OrganizationVersion", "ReportId", "EvidenceId",
                 "Candidate", "Evidence", "TraceId")
            VALUES (@snapshot, 'M1', 'ORG', @org, @report, @evidence_id, @candidate, @evidence, repeat('1', 32));
            INSERT INTO workflow.workflow_observations
                ("ResultId", "ObservationId", "WorkflowId", "Name", "Stage", "Label", "ScopeId", "OwnerId",
                 "WorkflowOwnerId", "OwnerKpiId", "SlaByPromise", "Slow", "HasOverdue", "SourceReferences")
            VALUES (@snapshot, 'fixture-observation', 'WF1', 'Fixture', 1, 'Automation', 'T1', 'private',
                'private', 'KPI', false, false, false, '[]'::jsonb);
            INSERT INTO scoped_evidence.workflow_stages (snapshot_id, scope_id, workflow_id, stage, period, backlog, bottleneck)
            VALUES (@snapshot, 'ORG', 'WF1', 1, DATE '2026-11-30', 5, false);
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
