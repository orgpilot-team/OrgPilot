using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Signals;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Persistence;

internal sealed class ScopedEvidenceProjectionStore(string connectionString) : IScopedEvidenceProjectionStore
{
    private static readonly string[] WorkloadSources = ["tasks", "task_events"];
    private static readonly string[] RevenueSources = ["orders", "order_events", "crm_leads", "crm_lead_events"];
    private static readonly string[] CapacitySources = ["staff_availability"];

    public async Task SaveAsync(ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, IReadOnlyList<WorkflowObservation> workflows, OrganizationRevision organization,
        CancellationToken cancellationToken)
    {
        var snapshot = projection.Snapshot;
        var scopeIds = organization.Units.Select(unit => unit.Id).Concat(organization.Teams.Select(team => team.Id))
            .ToHashSet(StringComparer.Ordinal);
        var metrics = runs.OrderBy(run => run.KpiId, StringComparer.Ordinal).SelectMany(run => run.Points
            .Where(p => p.Date == snapshot.Cutoff && p.Dimension is null && p.Status == "available" && p.Value.HasValue &&
                scopeIds.Contains(definitions[run.KpiId].EntityId))
            .Select(p => new
            {
                Scope = definitions[run.KpiId].EntityId,
                Measure = run.KpiId,
                p.Value,
                Source = run.QueryId
            })).ToArray();
        var stages = workflows.OrderBy(w => w.WorkflowId, StringComparer.Ordinal).ThenBy(w => w.Stage).Select(w => new
        {
            w.WorkflowId,
            w.Stage,
            w.WithinSla,
            w.SlaPopulation,
            w.MedianHours,
            w.Backlog,
            Bottleneck = w.Slow || w.HasOverdue
        }).ToArray();
        var teams = organization.Teams.OrderBy(t => t.Id, StringComparer.Ordinal).ToArray();
        var teamIds = teams.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var roster = organization.Staff.Where(s => teamIds.Contains(s.TeamId))
            .OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();
        if (roster.Select(staff => staff.Id).Distinct(StringComparer.Ordinal).Count() != roster.Length)
        {
            throw new InvalidDataException("The pinned organization has conflicting effective staff memberships.");
        }

        // Manager authorization needs the hierarchy and manager assignments, without the member roster.
        var hierarchy = organization with { Staff = [] };
        var hash = IntakeFingerprint.Of(new
        {
            EvidenceProjectionVersion.Current,
            projection.Hash,
            metrics,
            stages,
            hierarchy,
            roster
        });
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var manifest = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.projections
                (snapshot_id, policy_version, organization_version, cutoff, organization, content_hash)
            VALUES (@snapshot, @policy, @organization, @cutoff, @hierarchy, @hash) ON CONFLICT DO NOTHING
            """, connection, transaction);
        manifest.Parameters.AddWithValue("snapshot", snapshot.Id);
        manifest.Parameters.AddWithValue("policy", EvidenceProjectionVersion.Current);
        manifest.Parameters.AddWithValue("organization", snapshot.Versions.Organization);
        manifest.Parameters.AddWithValue("cutoff", snapshot.Cutoff);
        AddJson(manifest, "hierarchy", hierarchy);
        manifest.Parameters.AddWithValue("hash", hash);
        if (await manifest.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            await using var existing = new NpgsqlCommand("""
                SELECT content_hash FROM scoped_evidence.projections WHERE snapshot_id = @snapshot
                """, connection, transaction);
            existing.Parameters.AddWithValue("snapshot", snapshot.Id);
            if (await existing.ExecuteScalarAsync(cancellationToken) is not string previous || previous != hash)
            {
                throw new InvalidDataException("Rebuilding scoped evidence produced different content for the snapshot.");
            }

            await SaveMetricHistoryAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
            await SaveExactRevenueAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
            await SavePopulationPeriodsAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
            await SaveDashboardSupportAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        await using (var command = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.metric_points (snapshot_id, resource, scope_id, period, measure, value, source_query_id)
            SELECT @snapshot, 'metrics', "Scope", @cutoff, "Measure", "Value", "Source"
            FROM jsonb_to_recordset(@metrics) AS m("Scope" text, "Measure" text, "Value" numeric, "Source" text);
            INSERT INTO scoped_evidence.workflow_stages (snapshot_id, scope_id, workflow_id, stage, period, within_sla,
                sla_population, median_hours, backlog, bottleneck)
            SELECT @snapshot, 'ORG', "WorkflowId", "Stage", @cutoff, "WithinSla", "SlaPopulation", "MedianHours",
                "Backlog", "Bottleneck"
            FROM jsonb_to_recordset(@stages) AS w("WorkflowId" text, "Stage" integer, "WithinSla" integer,
                "SlaPopulation" integer, "MedianHours" numeric, "Backlog" integer, "Bottleneck" boolean)
            WHERE "SlaPopulation" IS NOT NULL OR "MedianHours" IS NOT NULL OR "Backlog" IS NOT NULL;
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("snapshot", snapshot.Id);
            command.Parameters.AddWithValue("cutoff", snapshot.Cutoff);
            AddJson(command, "metrics", metrics);
            AddJson(command, "stages", stages);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var monthKnown = projection.MonthStarts.TryGetValue(snapshot.Cutoff, out var dayInMonth);
        var monthStart = monthKnown ? snapshot.Cutoff.AddDays(1 - dayInMonth) : snapshot.Cutoff;
        await using (var command = new NpgsqlCommand(PostgreSqlProjection.Bind(DerivedMeasures), connection, transaction))
        {
            command.Parameters.AddWithValue("snapshot", snapshot.Id);
            command.Parameters.AddWithValue("cutoff", snapshot.Cutoff);
            command.Parameters.AddWithValue("workload_complete", CompleteSince(snapshot, WorkloadSources, DateOnly.MinValue));
            command.Parameters.AddWithValue("capacity_complete", CompleteSince(snapshot, CapacitySources, snapshot.Cutoff));
            command.Parameters.AddWithValue("revenue_complete", monthKnown && CompleteSince(snapshot, RevenueSources, monthStart));
            command.Parameters.AddWithValue("data", NpgsqlDbType.Jsonb,
                projection.InputFor([.. WorkloadSources, .. CapacitySources, .. RevenueSources]));
            AddJson(command, "teams", teams);
            AddJson(command, "roster", roster);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await SaveMetricHistoryAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
        await SaveExactRevenueAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
        await SavePopulationPeriodsAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
        await SaveDashboardSupportAsync(connection, transaction, projection, definitions, runs, scopeIds, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<bool> SaveWorkflowControlAsync(ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, IReadOnlyList<WorkflowStageRule> rules, OrganizationRevision organization,
        CancellationToken cancellationToken)
    {
        if (rules.Count != 12) return false;
        var cohorts = await WorkflowControlCohortReader.ReadAsync(connectionString, projection, definitions, runs, cancellationToken);
        if (WorkflowControlProjection.Build(projection, definitions, runs, rules, organization, cancellationToken, cohorts)
            is not { } payload) return false;
        var json = payload.GetRawText();
        if (System.Text.Encoding.UTF8.GetByteCount(json) > 2 * 1024 * 1024)
            throw new InvalidDataException("Workflow Control Room exceeds its aggregate projection bound.");
        var snapshot = projection.Snapshot.Id;
        var hash = IntakeFingerprint.Of(payload);
        var scope = payload.GetProperty("organizationScopeId").GetString()!;
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var insert = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.workflow_control_projections (snapshot_id, scope_id, payload, content_hash)
            VALUES (@snapshot, @scope, @payload, @hash) ON CONFLICT DO NOTHING
            """, connection, transaction);
        insert.Parameters.AddWithValue("snapshot", snapshot);
        insert.Parameters.AddWithValue("scope", scope);
        insert.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, json);
        insert.Parameters.AddWithValue("hash", hash);
        if (await insert.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            await using var existing = new NpgsqlCommand("""
                SELECT content_hash FROM scoped_evidence.workflow_control_projections
                WHERE snapshot_id=@snapshot AND scope_id=@scope
                """, connection, transaction);
            existing.Parameters.AddWithValue("snapshot", snapshot);
            existing.Parameters.AddWithValue("scope", scope);
            if (await existing.ExecuteScalarAsync(cancellationToken) is not string previous || previous != hash)
                throw new InvalidDataException("Rebuilding Workflow Control Room produced different content.");
        }
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task SaveDashboardSupportAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions, IReadOnlyList<KpiRun> runs,
        HashSet<string> scopeIds, CancellationToken token)
    {
        foreach (var run in runs.OrderBy(r => r.KpiId, StringComparer.Ordinal))
        {
            var definition = definitions[run.KpiId];
            if (definition.Dimension is not null || !scopeIds.Contains(definition.EntityId) ||
                run.SnapshotId != projection.Snapshot.Id || run.ProjectionHash != projection.Hash ||
                run.DefinitionId != definition.Id || run.ResultHash != IntakeFingerprint.Of(run.Points))
                continue;
            var (baseline, status) = SignalEngine.DashboardAssessment(definition, run, projection);
            long? numerator = null, population = null;
            // Do not infer counts from rounded averages. Reproduce the pinned daily KPI.
            var sql = run.KpiId switch
            {
                "K_ORG_ONTIME" => "SELECT count(*) FILTER(WHERE delivered_at<=promised_by),count(*),round(100.0*avg((delivered_at<=promised_by)::integer),1) FROM order_fact WHERE date(delivered_at)=@cutoff",
                "K_ORG_CSAT" => "SELECT NULL::bigint,count(*),round(avg(score),2) FROM csat WHERE date(answered_at)=@cutoff",
                _ => null
            };
            if (sql is not null && BaselineKpiSql.IsKnown(definition) &&
                BaselineKpiSql.Definitions.TryGetValue(definition.KpiId, out var original) &&
                definition.PostgreSql == original.PostgreSql &&
                CompleteSince(projection.Snapshot, definition.Dependencies.ToArray(), projection.Snapshot.Cutoff))
            {
                await using var zone = new NpgsqlCommand("SET LOCAL TIME ZONE 'Asia/Tehran'", connection, transaction);
                await zone.ExecuteNonQueryAsync(token);
                await using var read = new NpgsqlCommand(PostgreSqlProjection.Bind(sql), connection, transaction) { CommandTimeout = 30 };
                read.Parameters.AddWithValue("cutoff", projection.Snapshot.Cutoff);
                read.Parameters.AddWithValue("data", NpgsqlDbType.Jsonb, projection.InputFor(definition.Dependencies));
                await using var reader = await read.ExecuteReaderAsync(token);
                if (await reader.ReadAsync(token))
                {
                    var point = run.Points.SingleOrDefault(p => p.Date == projection.Snapshot.Cutoff && p.Dimension is null);
                    var reproduced = reader.IsDBNull(2) ? (decimal?)null : reader.GetDecimal(2);
                    var count = reader.GetInt64(1);
                    if (point is { Status: "available", Value: not null } && point.Value == reproduced ||
                        count == 0 && reproduced is null && (point is null || point.Status == "no_population"))
                    {
                        numerator = reader.IsDBNull(0) ? null : reader.GetInt64(0);
                        population = count;
                    }
                }
            }
            await using var command = new NpgsqlCommand(
                "SELECT kpi.record_dashboard_support(@query,@hash,@baseline,@status,@numerator,@population)", connection, transaction);
            command.Parameters.AddWithValue("query", run.QueryId);
            command.Parameters.AddWithValue("hash", run.ResultHash);
            command.Parameters.AddWithValue("baseline", NpgsqlDbType.Numeric, (object?)baseline ?? DBNull.Value);
            command.Parameters.AddWithValue("status", NpgsqlDbType.Text, (object?)status ?? DBNull.Value);
            command.Parameters.AddWithValue("numerator", NpgsqlDbType.Bigint, (object?)numerator ?? DBNull.Value);
            command.Parameters.AddWithValue("population", NpgsqlDbType.Bigint, (object?)population ?? DBNull.Value);
            if (await command.ExecuteScalarAsync(token) is not true)
                throw new InvalidDataException("Dashboard support differs from its immutable KPI query.");
        }
    }

    private async Task SavePopulationPeriodsAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions, IReadOnlyList<KpiRun> runs,
        HashSet<string> scopeIds, CancellationToken token)
    {
        var reader = new PostgreSqlKpiQuery(connectionString);
        foreach (var run in runs.OrderBy(run => run.KpiId, StringComparer.Ordinal))
        {
            var definition = definitions[run.KpiId];
            if (!scopeIds.Contains(definition.EntityId) || (PeriodPopulationSql.Resolve(definition) is null &&
                !PeriodPopulationSql.SupportsMonthToDate(definition)))
            {
                continue;
            }
            var periods = await reader.ReadPopulationPeriodsAsync(projection, definition, run, token);
            var shortPeriods = periods.Where(period => period.Through.DayNumber - period.From.DayNumber < 20).ToArray();
            var longPeriods = periods.Where(period => period.Through.DayNumber - period.From.DayNumber >= 20).ToArray();
            // Keep the already persisted short-window projection equivalent.
            await SavePeriodsAsync(shortPeriods, "SELECT kpi.record_period_population(@query,@hash,@values)");
            await SavePeriodsAsync(longPeriods, "SELECT kpi.record_long_period_population(@query,@hash,@values)");

            async Task SavePeriodsAsync(KpiPeriodValue[] values, string sql)
            {
                if (values.Length == 0)
                {
                    return;
                }
                await using var command = new NpgsqlCommand(sql, connection, transaction);
                command.Parameters.AddWithValue("query", run.QueryId);
                command.Parameters.AddWithValue("hash", run.ResultHash);
                AddJson(command, "values", values);
                if (await command.ExecuteScalarAsync(token) is not true)
                {
                    throw new InvalidDataException("Population period projection differs from its immutable query.");
                }
            }
        }
    }

    private async Task SaveExactRevenueAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions, IReadOnlyList<KpiRun> runs,
        HashSet<string> scopeIds, CancellationToken cancellationToken)
    {
        var reader = new PostgreSqlKpiQuery(connectionString);
        foreach (var run in runs.OrderBy(run => run.KpiId, StringComparer.Ordinal))
        {
            var definition = definitions[run.KpiId];
            if (!scopeIds.Contains(definition.EntityId) || PeriodRevenueSql.Resolve(definition) is null)
            {
                continue;
            }
            var exact = await reader.ReadExactRevenueAsync(projection, definition, run, cancellationToken);
            if (exact.Count == 0)
            {
                continue;
            }
            await using var command = new NpgsqlCommand("""
                SELECT kpi.record_period_revenue(@query,@hash,@amounts)
                """, connection, transaction);
            command.Parameters.AddWithValue("query", run.QueryId);
            command.Parameters.AddWithValue("hash", run.ResultHash);
            AddJson(command, "amounts", exact.Select(point => new { point.Date, point.Value }));
            if (await command.ExecuteScalarAsync(cancellationToken) is not true)
            {
                throw new InvalidDataException("Exact revenue projection does not match its immutable query.");
            }
        }
    }

    private static async Task SaveMetricHistoryAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions, IReadOnlyList<KpiRun> runs,
        HashSet<string> scopeIds, CancellationToken cancellationToken)
    {
        var snapshot = projection.Snapshot;
        var points = runs.OrderBy(run => run.KpiId, StringComparer.Ordinal).SelectMany(run =>
        {
            var definition = definitions[run.KpiId];
            return run.Points
                .Where(point => point.Date <= snapshot.Cutoff && point.Status == "available" && point.Value.HasValue &&
                    scopeIds.Contains(definition.EntityId) &&
                    (point.Dimension is null || point.Dimension.Length > 0 &&
                        definition.Dimension is "channel" or "category" or "city"))
                .OrderBy(point => point.Date)
                .ThenBy(point => point.Dimension, StringComparer.Ordinal)
                .Select(point => new
                {
                    Scope = definition.EntityId,
                    Period = point.Date,
                    Measure = run.KpiId,
                    DimensionType = point.Dimension is null ? "" : definition.Dimension,
                    DimensionValue = point.Dimension ?? "",
                    point.Value,
                    Source = run.QueryId
                });
        }).ToArray();
        var hash = IntakeFingerprint.Of(points);
        await using var manifest = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.metric_history_manifests (snapshot_id, content_hash)
            VALUES (@snapshot, @hash) ON CONFLICT DO NOTHING
            """, connection, transaction);
        manifest.Parameters.AddWithValue("snapshot", snapshot.Id);
        manifest.Parameters.AddWithValue("hash", hash);
        if (await manifest.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            await using var existing = new NpgsqlCommand("""
                SELECT content_hash FROM scoped_evidence.metric_history_manifests WHERE snapshot_id = @snapshot
                """, connection, transaction);
            existing.Parameters.AddWithValue("snapshot", snapshot.Id);
            if (await existing.ExecuteScalarAsync(cancellationToken) is not string previous || previous != hash)
            {
                throw new InvalidDataException("Rebuilding scoped KPI history produced different content for the snapshot.");
            }

            return;
        }

        await using var command = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.metric_history_points
                (snapshot_id, scope_id, period, measure, dimension_type, dimension_value, value, source_query_id)
            SELECT @snapshot, "Scope", "Period", "Measure", "DimensionType", "DimensionValue", "Value", "Source"
            FROM jsonb_to_recordset(@points) AS p("Scope" text, "Period" date, "Measure" text,
                "DimensionType" text, "DimensionValue" text, "Value" numeric, "Source" text)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", snapshot.Id);
        AddJson(command, "points", points);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static bool CompleteSince(DailySnapshot snapshot, string[] sources, DateOnly since) =>
        !snapshot.Issues.Any(issue => issue.Type is "missing" or "invalid" && sources.Contains(issue.Source) &&
            (issue.EffectiveDate is null || issue.EffectiveDate >= since));

    private static void AddJson<T>(NpgsqlCommand command, string name, T value) =>
        command.Parameters.AddWithValue(name, NpgsqlDbType.Jsonb, JsonSerializer.Serialize(value));

    private const string DerivedMeasures = """
        WITH team_scopes AS (
            SELECT "Id" team_id, "UnitId" unit_id FROM jsonb_to_recordset(@teams) AS t("Id" text, "UnitId" text)
        ), current_staff AS (
            SELECT "Id" member_id, "TeamId" team_id FROM jsonb_to_recordset(@roster) AS s("Id" text, "TeamId" text)
        ), open_counts AS (
            SELECT team_id, owner_id, count(*) n FROM task_fact
            WHERE @workload_complete AND date(created_at) <= @cutoff AND (done_at IS NULL OR date(done_at) > @cutoff)
            GROUP BY team_id, owner_id
        ), insert_workload AS (
            INSERT INTO scoped_evidence.member_workload (snapshot_id, scope_id, member_id, open_tasks)
            SELECT @snapshot, s.team_id, s.member_id, coalesce(o.n, 0)
            FROM current_staff s LEFT JOIN open_counts o ON o.team_id = s.team_id AND o.owner_id = s.member_id
            WHERE @workload_complete
        ), workload_totals AS (
            SELECT scope_id, coalesce(sum(o.n), 0) v
            FROM team_scopes t CROSS JOIN LATERAL (VALUES (t.team_id), (t.unit_id)) AS s(scope_id)
            LEFT JOIN open_counts o USING (team_id) WHERE @workload_complete GROUP BY scope_id
        ), capacity AS (
            SELECT scope_id, round(100.0 * count(*) FILTER (WHERE a.status = 'available') / count(*), 1) v
            FROM current_staff s JOIN team_scopes t USING (team_id)
            CROSS JOIN LATERAL (VALUES (t.team_id), (t.unit_id), ('ORG')) AS p(scope_id)
            LEFT JOIN staff_availability a ON a.team_id = s.team_id AND a.staff_id = s.member_id AND a.date = @cutoff
            WHERE @capacity_complete GROUP BY scope_id HAVING count(a.status) = count(*)
        ), sales_month AS (
            SELECT sum(r.b2c + r.b2b) net, t.target_million_toman * today.day_in_month / today.mdays target
            FROM cal today JOIN cal days ON days.jmonth = today.jmonth AND days.d <= today.d
            JOIN revenue_daily r ON r.d = days.d
            JOIN monthly_targets t ON t.jmonth = today.jmonth AND t.scope = 'U_SAL'
            WHERE @revenue_complete AND today.d = @cutoff AND t.target_million_toman > 0
            GROUP BY t.target_million_toman, today.day_in_month, today.mdays
        )
        INSERT INTO scoped_evidence.metric_points (snapshot_id, resource, scope_id, period, measure, value)
        SELECT @snapshot, 'workload-totals', scope_id, @cutoff, 'open_tasks', v FROM workload_totals
        UNION ALL SELECT @snapshot, 'metrics', scope_id, @cutoff, 'team_capacity_pct', v FROM capacity
        UNION ALL SELECT @snapshot, 'sales-target', 'U_SAL', @cutoff, 'net_revenue_million_toman', round(net / 1e6, 1)
            FROM sales_month
        UNION ALL SELECT @snapshot, 'sales-target', 'U_SAL', @cutoff, 'proportional_target_attainment_pct',
            round((100.0 * net / 1e6) / nullif(target, 0), 1) FROM sales_month;
        """;
}
