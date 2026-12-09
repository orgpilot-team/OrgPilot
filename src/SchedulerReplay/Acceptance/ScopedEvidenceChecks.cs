using System.Diagnostics;
using System.Text.Json;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.Acceptance;

internal static class ScopedEvidenceChecks
{
    internal static async Task RunAsync(string apiConnection, string auditConnection, string salesSnapshot,
        string workloadSnapshot, string latestSnapshot)
    {
        var connection = new NpgsqlConnectionStringBuilder(apiConnection) { MaxPoolSize = 1 };
        await using var source = NpgsqlDataSource.Create(connection.ConnectionString);
        var gateway = new PostgreSqlScopedQuery(source);
        const string issuer = "https://orgpilot-evaluation.invalid";
        string[] fixtureManagers = ["M01", "M02", "M03", "M07", "M09", "M11"];
        var identities = new ManagerIdentityResolver(fixtureManagers.Select(manager =>
            new ManagerIdentityBinding(issuer, $"fixture-{manager}", manager)));
        var evidence = new ScopedEvidenceService(identities, new AccessPolicy(), gateway,
            new AuditService(new AuditProbe()));
        var sales = await SnapshotAsync(salesSnapshot);
        var workload = await SnapshotAsync(workloadSnapshot);
        var latest = await SnapshotAsync(latestSnapshot);
        var kpi = new EvidenceRequest(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, "ORG", "K_ORG_NET_REV");
        var memberWork = new EvidenceRequest(EvidenceResource.Workload, EvidencePurpose.ManageWorkload, "T_WH");
        var totals = new EvidenceRequest(EvidenceResource.WorkloadTotals, EvidencePurpose.MonitorPerformance, "T_WH");
        var target = new EvidenceRequest(EvidenceResource.SalesTarget, EvidencePurpose.MonitorPerformance, "U_SAL");
        var passed = 0;

        var q03 = await ReadAsync("M02", sales, target);
        Check(q03.Outcome == "available" && q03.Rows.Count == 2 && q03.Rows.All(row =>
            row.GetProperty("scope_id").GetString() == "U_SAL" && row.GetProperty("period").GetString() == "2026-09-29") &&
            q03.Rows.Select(row => row.GetProperty("measure").GetString()).SequenceEqual(
                ["net_revenue_million_toman", "proportional_target_attainment_pct"]) &&
            q03.Rows.Select(row => row.GetProperty("value").GetDecimal()).SequenceEqual([4726.8m, 102.8m]),
            "Q03 matches the reference revenue and proportional sales target at the pinned cutoff");
        var q03Dashboard = DashboardSalesTarget.FromRead(sales, "U_SAL", new DateOnly(2026, 9, 29), q03);
        Check(q03Dashboard is { Outcome: "available", NetRevenueMillionToman: "4726.8",
                ProportionalTargetAttainmentPct: "102.8" } &&
            q03Dashboard.QueryId == q03.QueryId && q03Dashboard.SourceQueryIds.Count > 0,
            "Dashboard Q03 preserves the actual scoped result, exact values and source receipts.");
        if (OpenApiWireChecks.Enabled)
        {
            Check(OpenApiWireChecks.Matches("DashboardSalesTarget", q03Dashboard),
                "Actual serialized Q03 dashboard result conforms to web-v1.");
        }
        var q03Denied = await ReadAsync("M03", sales, target);
        Check(DashboardSalesTarget.FromRead(sales, "U_SAL", new DateOnly(2026, 9, 29), q03Denied) is null,
            "Dashboard Q03 cannot turn a denied evidence read into a visible result.");
        Check(DashboardSalesTarget.FromRead(sales, "U_SAL", new DateOnly(2026, 9, 30), q03) is
            { Outcome: "data_unavailable", NetRevenueMillionToman: null, ProportionalTargetAttainmentPct: null },
            "Dashboard Q03 rejects evidence from another cutoff.");
        Check(DashboardSalesTarget.FromRead(sales, "U_SAL", new DateOnly(2026, 9, 29),
                q03 with { Rows = [q03.Rows[0]] }) is
            { Outcome: "data_unavailable", NetRevenueMillionToman: null, ProportionalTargetAttainmentPct: null },
            "Dashboard Q03 never infers missing revenue or attainment.");
        Console.WriteLine($"Q03 values: {string.Join(", ", q03.Rows.Select(row => row.GetProperty("value").GetDecimal()))}");
        Check((await ReadAsync("M03", sales, target)).Outcome == "refused_out_of_scope", "Sales target rejects another unit");
        var executiveKpi = await ReadAsync("M01", latest, kpi);
        Check(executiveKpi.Rows.Count == 1, "Executive organization KPI");
        var latestProjection = await gateway.ReadProjectionAsync(latest.Id, default)
            ?? throw new InvalidDataException("Missing latest projection.");
        var cutoff = await gateway.ReadCutoffAsync(latest.Id, default)
            ?? throw new InvalidDataException("Missing latest cutoff.");
        var countGrant = new AccessPolicy().Authorize(new("M01"), latestProjection,
            kpi with { Measure = "K_ORG_ORDERS" })!;
        var countCurrent = new RegisteredMetricSelection("ORG", ["K_ORG_ORDERS"],
            cutoff.AddDays(-1), cutoff, null, null, 20);
        var countPrevious = countCurrent with { PeriodStart = cutoff.AddDays(-3), PeriodEnd = cutoff.AddDays(-2) };
        var currentCounts = await gateway.ReadVerifiedMetricHistoryAsync(countGrant, countCurrent, default);
        var previousCounts = await gateway.ReadVerifiedMetricHistoryAsync(countGrant, countPrevious, default);
        Check(currentCounts.Count > 0 && previousCounts.Count > 0,
            "Real registered order count history has verified observations in both adjacent periods.");
        var countQueries = currentCounts.Concat(previousCounts).Select(row => row.Metric.QueryId)
            .Distinct(StringComparer.Ordinal).ToArray();
        Check(await gateway.ReadPeriodAggregationAsync(countGrant, countQueries, default) == "sum_daily_counts",
            "Exact registered order count SQL authorizes additive aggregation against real receipts.");
        Check(await gateway.ReadPeriodAggregationAsync(countGrant, [.. countQueries, "unknown-query"], default) is null,
            "An unverified query cannot obtain a registered period method.");
        var revenueGrant = new AccessPolicy().Authorize(new("M01"), latestProjection, kpi)!;
        Check(await gateway.ReadPeriodAggregationAsync(revenueGrant, countQueries, default) is null,
            "An authorized count receipt cannot confer an aggregation method on a different measure.");
        var revenueSelection = countCurrent with { Measures = ["K_ORG_NET_REV"] };
        var revenueHistory = await gateway.ReadVerifiedMetricHistoryAsync(revenueGrant, revenueSelection, default);
        Check(revenueHistory.Count > 0, "Revenue history is available for real persisted receipts.");
        var revenuePoint = revenueHistory[0].Metric;
        var revenueDay = revenueSelection with { PeriodStart = revenuePoint.Period, PeriodEnd = revenuePoint.Period };
        Check(await gateway.ReadPeriodRevenueAsync(revenueGrant, revenueDay, revenuePoint.QueryId, default) == revenuePoint.Value,
            "Persisted exact revenue reproduces the authorized registered daily value.");
        Check(await gateway.ReadPeriodRevenueAsync(revenueGrant, revenueDay, countQueries[0], default) is null,
            "A count query cannot read exact revenue.");
        Check(await gateway.ReadPeriodRevenueAsync(revenueGrant with { Snapshot = revenueGrant.Snapshot with { Id = sales.Id } },
                revenueDay, revenuePoint.QueryId, default) is null,
            "A query from another snapshot cannot read exact revenue.");
        Check(await gateway.ReadPopulationPeriodAsync(countGrant, countCurrent, countQueries[0], default) is null,
            "A count query has no raw-population aggregate projection.");
        Check((await ReadAsync("M01", latest, kpi with { ScopeId = "U_SAL", Measure = null })).Rows.Count > 0,
            "Executive unit drill");
        Check((await ReadAsync("M01", latest, kpi with { ScopeId = "T_WH", Measure = null })).Outcome == "refused_out_of_scope",
            "Executive direct team drill denied");
        var workflows = await ReadAsync("M01", latest, new(EvidenceResource.Workflow, EvidencePurpose.MonitorWorkflows, "ORG"));
        Check(workflows.Rows.Count == 12 && workflows.Rows.All(row => HasFields(row,
            "workflow_id", "stage", "period", "within_sla", "sla_population", "median_hours", "backlog", "bottleneck")),
            "Executive cross-unit workflow projection");
        var q06 = await ReadAsync("M11", latest, kpi);
        Check(q06.Outcome == "refused_out_of_scope", "Q06 refuses company revenue");
        Check((await ReadAsync("M11", latest, kpi with { ScopeId = "T_MKT", Measure = null })).Rows.Count > 0 &&
            (await ReadAsync("M11", sales, kpi with { ScopeId = "T_MKT", Measure = null })).Outcome == "refused_out_of_scope",
            "Pinned organization excludes a manager before their team becomes active");

        using var requestTrace = new Activity("fixture.evidence-request").SetIdFormat(ActivityIdFormat.W3C).Start();
        var q10 = await ReadAsync("M07", workload, memberWork);
        requestTrace.Stop();
        Check(q10.Outcome == "available" && q10.Rows.All(row => HasFields(row, "member_id", "open_tasks")) &&
            q10.Rows.Select(row => (row.GetProperty("member_id").GetString(), row.GetProperty("open_tasks").GetInt32()))
                .SequenceEqual([("E08", 1), ("E09", 1), ("E10", 8), ("E11", 0), ("E12", 0)]),
            "Q10 returns exactly the two approved fields for direct warehouse members");
        Console.WriteLine($"Q10 counts: {string.Join(", ", q10.Rows.Select(row => row.GetProperty("open_tasks").GetInt32()))}");
        Check((await ReadAsync("M03", workload, memberWork)).Outcome == "refused_out_of_scope", "Q11 refuses individual workload");
        var teamTotal = await ReadAsync("M03", workload, totals);
        Check(teamTotal.Rows.Count == 1 && HasFields(teamTotal.Rows[0], "scope_id", "period", "measure", "value") &&
            teamTotal.Rows[0].GetProperty("value").GetInt32() == q10.Rows.Sum(row => row.GetProperty("open_tasks").GetInt32()),
            "Operations manager receives a warehouse total and no individual columns");
        Check((await ReadAsync("M03", workload, totals with { ScopeId = "T_SHP" })).Outcome == "available" &&
            (await ReadAsync("M03", workload, totals with { ScopeId = "T_CMP" })).Outcome == "refused_out_of_scope",
            "Operations reads subordinate teams and cannot read a sibling unit's team");
        Check((await ReadAsync("M09", latest, kpi with { ScopeId = "T_CMP", Measure = null })).Outcome == "refused_out_of_scope",
            "Q13 refuses the Complaints scope for the Response supervisor");
        var capacity = await ReadAsync("M07", latest, kpi with { ScopeId = "T_WH", Measure = "team_capacity_pct" });
        Check(capacity.Rows.Count == 1 && HasFields(capacity.Rows[0], "scope_id", "period", "measure", "value", "source_query_id") &&
            capacity.Rows[0].GetProperty("value").GetDecimal() is >= 0m and <= 100m,
            "Team capacity is a single aggregate with no individual availability fields");
        Check((await ReadAsync("M07", workload, memberWork with { Purpose = EvidencePurpose.MonitorPerformance })).Outcome ==
            "refused_out_of_scope", "Individual data requires the workload-management purpose");
        Check((await ReadAsync(null, latest, kpi)).Outcome == "refused_out_of_scope" &&
            (await ReadAsync("evaluation-scheduler", latest, kpi)).Outcome == "refused_out_of_scope",
            "No principal and the Scheduler control principal are denied");
        Check((await ReadAsync("M01", latest with { OrganizationVersion = "wrong" }, kpi)).Outcome == "refused_out_of_scope" &&
            (await ReadAsync("M01", latest with { PolicyVersion = "wrong" }, kpi)).Outcome == "refused_out_of_scope",
            "Wrong organization and policy versions are denied");
        var missing = await ReadAsync("M01", latest, kpi with { Measure = "unregistered request text" });
        Check(missing.Outcome == "data_unavailable" &&
            (await ReadAsync("M01", latest with { Id = "absent-snapshot" }, kpi)).Outcome == "data_unavailable",
            "Missing in-scope measure and absent projection are distinct from denials");
        var unknownScope = await ReadAsync("M01", latest, kpi with
        {
            ScopeId = "unregistered scope text",
            Measure = "unregistered request text"
        });
        Check(unknownScope.Outcome == "refused_out_of_scope", "Unknown scope is denied");

        await using (var db = await source.OpenConnectionAsync())
        await using (var tx = await db.BeginTransactionAsync())
        {
            Check(await CountAsync(db, tx, "SELECT count(*) WHERE NOT has_table_privilege('scoped_evidence.workload', 'SELECT')") ==
                1, "API login only gets the reader grant after an explicit role switch");
            await ExecuteAsync(db, tx, "SET LOCAL ROLE orgpilot_scoped_evidence_reader");
            Check(await CountAsync(db, tx, "SELECT count(*) FROM scoped_evidence.workload") == 0,
                "Reused pooled connection has no previous grant");
            Check(await CountAsync(db, tx, """
                SELECT count(*) FROM pg_catalog.pg_class
                WHERE oid IN ('scoped_evidence.metric_points'::regclass, 'scoped_evidence.workflow_stages'::regclass,
                    'scoped_evidence.member_workload'::regclass) AND relrowsecurity AND relforcerowsecurity
                """) == 3, "PostgreSQL forces RLS on all three projection tables");
            Check(await CountAsync(db, tx, """
                SELECT count(*) WHERE NOT has_table_privilege('scoped_evidence.request_grants', 'INSERT')
                    AND NOT has_table_privilege('scoped_evidence.projections', 'SELECT')
                    AND NOT has_table_privilege('scoped_evidence.metric_points', 'SELECT')
                    AND NOT has_table_privilege('scoped_evidence.read_receipts', 'SELECT')
                    AND NOT has_table_privilege('scoped_evidence.workload', 'INSERT')
                """) == 1, "Reduced role cannot read policy data or base rows, write grants or query output, or read audit");
            await tx.RollbackAsync();
        }

        await VerifyDatabaseGrantAsync(source, connection.ConnectionString, workload, q10.Rows.Count, Check);
        await using var auditSource = NpgsqlDataSource.Create(auditConnection);
        await using var audit = auditSource.CreateCommand("""
            SELECT count(*) FROM scoped_evidence.read_receipts WHERE query_id = @id
              AND snapshot_id = @snapshot AND manager_id = 'M07' AND purpose = 'manage-workload'
              AND resource = 'workload' AND scope_id = 'T_WH' AND outcome = 'available'
              AND result_hash ~ '^[a-f0-9]{64}$' AND trace_id = @trace
            """);
        audit.Parameters.AddWithValue("id", q10.QueryId);
        audit.Parameters.AddWithValue("snapshot", workload.Id);
        audit.Parameters.AddWithValue("trace", requestTrace.TraceId.ToHexString());
        Check((long?)await audit.ExecuteScalarAsync() == 1, "Receipt preserves the parent request trace and pinned snapshot");
        await using var redaction = auditSource.CreateCommand("""
            SELECT count(*) FROM scoped_evidence.read_receipts WHERE
                (query_id = @available AND scope_id = 'ORG' AND measure = 'K_ORG_NET_REV' AND outcome = 'available') OR
                (query_id = @missing AND scope_id = 'ORG' AND measure IS NULL AND outcome = 'data_unavailable') OR
                (query_id = @denied AND scope_id = 'ORG' AND measure IS NULL AND outcome = 'refused_out_of_scope') OR
                (query_id = @unknown AND scope_id = '' AND measure IS NULL AND outcome = 'refused_out_of_scope')
            """);
        redaction.Parameters.AddWithValue("available", executiveKpi.QueryId);
        redaction.Parameters.AddWithValue("missing", missing.QueryId);
        redaction.Parameters.AddWithValue("denied", q06.QueryId);
        redaction.Parameters.AddWithValue("unknown", unknownScope.QueryId);
        Check((long?)await redaction.ExecuteScalarAsync() == 4,
            "Receipts keep verified query identifiers and omit unverified request text");
        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");

        async Task<EvidenceSnapshot> SnapshotAsync(string id) =>
            (await gateway.ReadProjectionAsync(id, default))?.Snapshot
                ?? throw new InvalidOperationException($"Missing evidence projection for {id}.");

        Task<EvidenceRead> ReadAsync(string? manager, EvidenceSnapshot snapshot, EvidenceRequest request) =>
            evidence.ReadAsync(manager is null ? null : new VerifiedLogin(issuer, $"fixture-{manager}"),
                snapshot, request, default);

        void Check(bool condition, string name)
        {
            if (!condition)
            {
                throw new InvalidOperationException(name);
            }

            passed++;
            Console.WriteLine($"PASS {name}");
        }
    }

    private static async Task VerifyDatabaseGrantAsync(NpgsqlDataSource source, string connectionString,
        EvidenceSnapshot snapshot, int expected, Action<bool, string> check)
    {
        await using var db = await source.OpenConnectionAsync();
        await using (var grant = await db.BeginTransactionAsync())
        {
            await BindAsync(db, grant, snapshot, "manage-workload");
            check(await CountAsync(db, grant, "SELECT count(*) FROM scoped_evidence.workload") == expected &&
                await CountAsync(db, grant, "SELECT count(*) FROM scoped_evidence.metrics") == 0,
                "RLS independently limits an unfiltered read to its snapshot, team and resource");
            await using var otherConnection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString)
            {
                Pooling = false
            }.ConnectionString);
            await otherConnection.OpenAsync();
            await using var other = await otherConnection.BeginTransactionAsync();
            await ExecuteAsync(otherConnection, other, "SET LOCAL ROLE orgpilot_scoped_evidence_reader");
            check(await CountAsync(otherConnection, other, "SELECT count(*) FROM scoped_evidence.workload") == 0,
                "An overlapping database session cannot see the active grant");
        }

        await using var wrongPurpose = await db.BeginTransactionAsync();
        await BindAsync(db, wrongPurpose, snapshot, "monitor-performance");
        check(await CountAsync(db, wrongPurpose, "SELECT count(*) FROM scoped_evidence.workload") == 0,
            "RLS rejects the right resource and team under the wrong purpose");
    }

    private static async Task BindAsync(NpgsqlConnection db, NpgsqlTransaction transaction,
        EvidenceSnapshot snapshot, string purpose)
    {
        await using (var bind = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.request_grants
                (snapshot_id, policy_version, organization_version, manager_id, resource, purpose, scope_id)
            VALUES (@snapshot, @policy, @organization, 'M07', 'workload', @purpose, 'T_WH');
            SET LOCAL ROLE orgpilot_scoped_evidence_reader;
            """, db, transaction))
        {
            bind.Parameters.AddWithValue("snapshot", snapshot.Id);
            bind.Parameters.AddWithValue("policy", snapshot.PolicyVersion);
            bind.Parameters.AddWithValue("organization", snapshot.OrganizationVersion);
            bind.Parameters.AddWithValue("purpose", purpose);
            await bind.ExecuteNonQueryAsync();
        }
    }

    private static bool HasFields(JsonElement row, params string[] columns) =>
        row.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal).SetEquals(columns);

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return (long)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("No count returned."));
    }
}
