using System.Text.Json;
using System.Text.Json.Nodes;
using OrgPilot.ChartPresentation.Contracts;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed class PostgreSqlScopedQuery(NpgsqlDataSource dataSource, ProductReplayContext? replay = null,
    decimal maximumAdHocPlanCost = 10_000) : IAdHocEvidenceQueryPort, IReportEvidencePort,
    ICommandReceiptPort, IPinnedArchivePort, INativeKpiEvidencePort, IQuestionEvidencePort, IDashboardEvidencePort, IPublishedReportReadPort
{
    private const int MaximumRows = 256;
    private readonly decimal MaximumAdHocPlanCost = maximumAdHocPlanCost > 0
        ? maximumAdHocPlanCost
        : throw new ArgumentOutOfRangeException(nameof(maximumAdHocPlanCost));

    public async Task<EvidenceProjection?> ReadLatestProjectionAsync(CancellationToken cancellationToken)
    {
        if (replay is not null) return (await replay.ReadAsync(cancellationToken))?.Projection;

        await using var command = dataSource.CreateCommand("""
            WITH latest AS (
                SELECT snapshot_id, cutoff FROM scoped_evidence.projections ORDER BY cutoff DESC LIMIT 2
            )
            SELECT snapshot_id FROM latest
            WHERE cutoff = (SELECT max(cutoff) FROM latest)
                AND (SELECT count(*) FROM latest WHERE cutoff = (SELECT max(cutoff) FROM latest)) = 1
            """);
        return await command.ExecuteScalarAsync(cancellationToken) is string snapshotId
            ? await ReadProjectionAsync(snapshotId, cancellationToken)
            : null;
    }

    public async Task<EvidenceProjection?> ReadProjectionAtCutoffAsync(DateOnly cutoff, CancellationToken token)
    {
        if (replay is not null)
        {
            var rows = await ReadReplayDatesAsync(cutoff, cutoff, token);
            return rows.SingleOrDefault(row => row.Preferred) is { } row
                ? await ReadProjectionAsync(row.SnapshotId, token) : null;
        }

        await using var command = dataSource.CreateCommand("""
            SELECT scoped_evidence.resolve_dashboard_snapshot(@cutoff)
            """);
        command.Parameters.AddWithValue("cutoff", cutoff);
        return await command.ExecuteScalarAsync(token) is string snapshotId
            ? await ReadProjectionAsync(snapshotId, token) : null;
    }

    public async Task<IReadOnlyList<(DateOnly Date, string SnapshotId, string? CorrectionReason)>> ReadDashboardDatesAsync(
        DateOnly from, DateOnly through, CancellationToken token)
    {
        if (from > through || through.DayNumber - from.DayNumber > 30)
        {
            return [];
        }
        if (replay is not null)
        {
            return (await ReadReplayDatesAsync(from, through, token)).Where(row => row.Preferred)
                .Select(row => (row.Date, row.SnapshotId, row.Reason)).ToArray();
        }

        await using var command = dataSource.CreateCommand("""
            SELECT * FROM scoped_evidence.read_dashboard_dates(@from,@through)
            """);
        command.Parameters.AddWithValue("from", from);
        command.Parameters.AddWithValue("through", through);
        var rows = new List<(DateOnly, string, string?)>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            rows.Add((reader.GetFieldValue<DateOnly>(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2)));
        }
        return rows;
    }

    public async Task<IReadOnlyList<(DateOnly Date, string SnapshotId)>> ReadWorkflowDatesAsync(
        DateOnly from, DateOnly through, CancellationToken token)
    {
        if (from > through || through.DayNumber - from.DayNumber > 30) return [];
        if (replay is not null)
        {
            return (await ReadReplayDatesAsync(from, through, token)).Select(row => (row.Date, row.SnapshotId)).ToArray();
        }

        // The existing resolver fails closed on an ambiguous or incomplete restatement chain.
        // Only dates with a valid resolution can expose any revision; no raw business data is read.
        await using var command = dataSource.CreateCommand("""
            WITH dates AS MATERIALIZED (
                SELECT DISTINCT cutoff FROM scoped_evidence.projections WHERE cutoff BETWEEN @from AND @through
            ), resolved AS MATERIALIZED (
                SELECT cutoff, scoped_evidence.resolve_dashboard_snapshot(cutoff) AS preferred FROM dates
            )
            SELECT p.cutoff,p.snapshot_id
            FROM scoped_evidence.projections p JOIN resolved r ON r.cutoff=p.cutoff
            WHERE r.preferred IS NOT NULL
            ORDER BY p.cutoff DESC,(p.snapshot_id=r.preferred) DESC,p.snapshot_id
            LIMIT 257
            """);
        command.Parameters.AddWithValue("from", from);
        command.Parameters.AddWithValue("through", through);
        var rows = new List<(DateOnly, string)>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            if (rows.Count == 256) throw new InvalidDataException("Workflow revision discovery exceeds its bound.");
            rows.Add((reader.GetFieldValue<DateOnly>(0), reader.GetString(1)));
        }
        return rows;
    }

    private sealed record ReplayDate(DateOnly Date, string SnapshotId, string? Reason, bool Preferred);

    private async Task<IReadOnlyList<ReplayDate>> ReadReplayDatesAsync(DateOnly from, DateOnly through,
        CancellationToken token)
    {
        if (replay is null || await replay.ReadAsync(token) is not { } active || from > active.Run.Cutoff) return [];

        await using var command = dataSource.CreateCommand("""
            SELECT * FROM scoped_evidence.read_product_replay_dates(@replay,@drop,@from,@through)
            """);
        AddReplaySelection(command, replay.Selection);
        command.Parameters.AddWithValue("from", from);
        command.Parameters.AddWithValue("through", through > active.Run.Cutoff ? active.Run.Cutoff : through);
        var rows = new List<ReplayDate>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            if (rows.Count == MaximumRows) throw new InvalidDataException("Replay revision discovery exceeds its bound.");
            rows.Add(new(reader.GetFieldValue<DateOnly>(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetBoolean(3)));
        }
        return rows;
    }

    private static void AddReplaySelection(NpgsqlCommand command, ProductReplaySelection selection)
    {
        command.Parameters.AddWithValue("replay", selection.ReplayId);
        command.Parameters.AddWithValue("drop", selection.LastDropDay);
    }

    public async Task<DateOnly?> ReadCutoffAsync(string snapshotId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT cutoff FROM scoped_evidence.projections WHERE snapshot_id = @snapshot
            """);
        command.Parameters.AddWithValue("snapshot", snapshotId);
        return await command.ExecuteScalarAsync(cancellationToken) is DateOnly cutoff ? cutoff : null;
    }

    public async Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT organization_version, policy_version, organization::text
            FROM scoped_evidence.projections WHERE snapshot_id = @snapshot
            """);
        command.Parameters.AddWithValue("snapshot", snapshotId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var organization = JsonSerializer.Deserialize<OrganizationRevision>(reader.GetString(2))
            ?? throw new InvalidDataException("The scoped projection is missing its pinned organization.");
        return new(new(snapshotId, reader.GetString(0), reader.GetString(1)), organization);
    }

    public Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken) =>
        ReadCoreAsync(grant, null, null, cancellationToken);

    public async Task<IReadOnlyList<JsonElement>> ReadWorkflowControlAsync(EvidenceGrant grant, bool identityOnly,
        CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.Workflow ||
            grant.Request.Purpose != EvidencePurpose.MonitorWorkflows)
            throw new UnauthorizedAccessException("Workflow Control Room requires a workflow grant.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: true, cancellationToken);
        var sql = identityOnly ? """
            SELECT jsonb_build_object('snapshot',payload->'snapshot','requiredScopes',(
                SELECT COALESCE(jsonb_agg(DISTINCT scope ORDER BY scope),'[]'::jsonb) FROM (
                    SELECT payload->>'organizationScopeId' AS scope
                    UNION SELECT value->>'scopeId' FROM jsonb_each(payload->'populations')
                    UNION SELECT jsonb_array_elements_text(w->'scopeIds')
                        FROM jsonb_array_elements(payload->'workflows') w
                    UNION SELECT w->'ownership'->>'scopeId' FROM jsonb_array_elements(payload->'workflows') w
                    UNION SELECT s->'ownership'->>'scopeId' FROM jsonb_array_elements(payload->'workflows') w
                        CROSS JOIN LATERAL jsonb_array_elements(w->'stages') s
                    UNION SELECT jsonb_array_elements_text(s->'ownership'->'candidateScopeIds')
                        FROM jsonb_array_elements(payload->'workflows') w
                        CROSS JOIN LATERAL jsonb_array_elements(w->'stages') s
                ) required WHERE scope IS NOT NULL))::text
            FROM scoped_evidence.workflow_control LIMIT 2
            """ : """
            SELECT payload::text,scoped_evidence.read_workflow_signals(@snapshot,@scope,@manager)::text
            FROM scoped_evidence.workflow_control LIMIT 2
            """;
        var rows = new List<JsonElement>();
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            if (!identityOnly)
            {
                command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
                command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
                command.Parameters.AddWithValue("manager", grant.ManagerId);
            }
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count != 0) throw new InvalidDataException("Workflow Control Room has duplicate projections.");
                var json = reader.GetString(0);
                if (System.Text.Encoding.UTF8.GetByteCount(json) > 2 * 1024 * 1024)
                    throw new InvalidDataException("Workflow Control Room exceeded its read bound.");
                using var document = JsonDocument.Parse(json);
                rows.Add(identityOnly ? document.RootElement.Clone() :
                    AddWorkflowSignals(document.RootElement, reader.IsDBNull(1) ? null : reader.GetString(1)));
            }
        }
        await transaction.RollbackAsync(cancellationToken);
        return rows;
    }

    private static JsonElement AddWorkflowSignals(JsonElement projection, string? context)
    {
        // The caller disposes its JsonDocument before returning the row. Preserve
        // the pinned aggregate even when no unique recipient signal context exists.
        if (context is null) return projection.Clone();
        using var document = JsonDocument.Parse(context);
        var allowed = document.RootElement.EnumerateArray().ToArray();
        var room = JsonNode.Parse(projection.GetRawText())!.AsObject();
        var results = projection.GetProperty("results");
        var populations = projection.GetProperty("populations");
        foreach (var workflow in room["workflows"]!.AsArray())
        {
            var w = workflow!.AsObject();
            w["signals"] = References([w["kpiResultId"]!.GetValue<string>()], partial: false);
            foreach (var item in w["stages"]!.AsArray())
            {
                var stage = item!.AsObject();
                // Legacy stage signals used different populations and bottleneck rules.
                // Expose only direct registered-KPI signals; stage coverage stays partial.
                var direct = stage["rows"]!.AsArray().Where(row => row!["relation"]!.GetValue<string>() == "direct")
                    .Select(row => row!["resultId"]!.GetValue<string>()).ToArray();
                stage["signals"] = References(direct, partial: true);
            }
        }
        return JsonSerializer.SerializeToElement(room);

        JsonNode References(IEnumerable<string> resultIds, bool partial)
        {
            var refs = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var id in resultIds)
            {
                var result = results.GetProperty(id);
                var scope = populations.GetProperty(result.GetProperty("populationId").GetString()!).GetProperty("scopeId").GetString();
                var dimension = result.TryGetProperty("dimension", out var d) ? d.GetProperty("value").GetString() : null;
                foreach (var signal in allowed.Where(s => s.GetProperty("kpi").GetString() == result.GetProperty("metricId").GetString() &&
                    s.GetProperty("scope").GetString() == scope && s.GetProperty("dimension").GetString() == dimension))
                    refs[signal.GetProperty("id").GetString()!] = signal.GetProperty("lifecycle").GetString()!;
            }
            return JsonSerializer.SerializeToNode(new
            {
                availability = partial ? "partial" : "available",
                value = partial && refs.Count == 0 ? null : refs.Select(pair => new { id = pair.Key, lifecycle = pair.Value }).ToArray()
            })!;
        }
    }

    public Task<IReadOnlyList<JsonElement>> ReadAdHocAsync(EvidenceGrant grant, AdHocEvidenceQuery statement,
        CancellationToken cancellationToken, bool explainLimits = false) =>
        ReadCoreAsync(grant, statement, null, cancellationToken, explainLimits: explainLimits);

    public Task<IReadOnlyList<JsonElement>> ReadMetricPeriodEndpointsAsync(EvidenceGrant grant,
        AdHocEvidenceQuery statement, CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            statement.Relation is not ("metrics" or "metric_history") ||
            MetricQuestionPeriod.FromQuery(statement) is null)
            throw new InvalidDataException("A metric period read requires authorized, bounded metric evidence.");

        return ReadCoreAsync(grant, statement, null, cancellationToken, metricPeriodEndpoints: true, explainLimits: true);
    }

    public Task<IReadOnlyList<JsonElement>> ReadReportDrillsAsync(EvidenceGrant grant, DateOnly cutoff,
        CancellationToken cancellationToken) => ReadCoreAsync(grant, null, cutoff, cancellationToken);

    private async Task<IReadOnlyList<JsonElement>> ReadCoreAsync(EvidenceGrant grant, AdHocEvidenceQuery? statement,
        DateOnly? drillCutoff, CancellationToken cancellationToken, bool metricPeriodEndpoints = false,
        bool explainLimits = false)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: true, cancellationToken);

        var rows = new List<JsonElement>();
        var sql = drillCutoff is not null ? """
            SELECT to_jsonb(m)::text FROM scoped_evidence.metric_history m
            WHERE m.scope_id = @scope AND m.period = @cutoff AND m.dimension_type IS NOT NULL
            ORDER BY m.measure, m.dimension_type, m.dimension_value LIMIT @limit
            """ : statement is null ? RegisteredSql(grant.Request.Resource) :
                metricPeriodEndpoints ? MetricPeriodEndpointSql(statement) : AdHocSql(statement);
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            if (drillCutoff is { } cutoff)
            {
                command.Parameters.AddWithValue("cutoff", cutoff);
                command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
                command.Parameters.AddWithValue("limit", MaximumRows + 1);
            }
            else
            {
                AddReadParameters(command, grant, statement);
            }
            if (statement is not null)
            {
                await using var explain = new NpgsqlCommand("EXPLAIN (FORMAT JSON) " + sql, connection, transaction);
                AddReadParameters(explain, grant, statement);
                var planJson = await explain.ExecuteScalarAsync(cancellationToken) as string
                    ?? throw new InvalidDataException("PostgreSQL did not return a query plan.");
                using var plan = JsonDocument.Parse(planJson);
                if (plan.RootElement[0].GetProperty("Plan").GetProperty("Total Cost").GetDecimal() > MaximumAdHocPlanCost)
                {
                    if (explainLimits)
                        throw new BoundedEvidenceReadException("The ad-hoc query exceeds its execution cost limit.");
                    throw new InvalidDataException("The ad-hoc query exceeds its execution cost limit.");
                }
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count == MaximumRows)
                {
                    if (explainLimits)
                        throw new BoundedEvidenceReadException("The scoped read exceeded its registered row limit.");
                    throw new InvalidDataException("The scoped read exceeded its registered row limit.");
                }

                using var row = JsonDocument.Parse(reader.GetString(0));
                rows.Add(row.RootElement.Clone());
            }
        }

        // The request grant and restricted role both expire with this transaction, even on pooled connections.
        await transaction.RollbackAsync(cancellationToken);
        return rows;
    }

    public async Task<IReadOnlyList<JsonElement>> ReadDecisionEffectsAsync(EvidenceGrant grant,
        string? replayRunId, CancellationToken token)
    {
        if (grant.Request.Resource != EvidenceResource.DecisionEffects ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance)
            throw new UnauthorizedAccessException();

        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("""
            SELECT value::text FROM decision_follow_up.read_scoped_effects(@snapshot,@scope,@run) AS rows(value)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        command.Parameters.AddWithValue("run", NpgsqlDbType.Text, (object?)replayRunId ?? DBNull.Value);
        var rows = new List<JsonElement>();
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            while (await reader.ReadAsync(token))
            {
                if (rows.Count == MaximumRows)
                    throw new InvalidDataException("The decision effect read exceeded its registered row limit.");
                using var document = JsonDocument.Parse(reader.GetString(0));
                rows.Add(document.RootElement.Clone());
            }
        }
        await transaction.RollbackAsync(token);
        return rows;
    }

    public async Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO scoped_evidence.read_receipts (query_id, manager_id, snapshot_id, organization_version,
                policy_version, resource, purpose, scope_id, measure, outcome, result_hash, trace_id, question_id, validated_sql,
                agent_job_id, agent_attempt_number)
            VALUES (@id, @manager, @snapshot, @organization, @policy, @resource, @purpose, @scope, @measure,
                @outcome, @hash, @trace, @question, @sql, @job, @attempt)
            """);
        AddScope(command, receipt.ManagerId, receipt.Snapshot, receipt.Request);
        command.Parameters.AddWithValue("id", receipt.QueryId);
        command.Parameters.AddWithValue("outcome", receipt.Outcome);
        command.Parameters.AddWithValue("measure", NpgsqlDbType.Text, (object?)receipt.Request.Measure ?? DBNull.Value);
        command.Parameters.AddWithValue("hash", receipt.ResultHash);
        command.Parameters.AddWithValue("trace", receipt.TraceId);
        command.Parameters.AddWithValue("question", NpgsqlDbType.Text, (object?)receipt.QuestionId ?? DBNull.Value);
        command.Parameters.AddWithValue("sql", NpgsqlDbType.Text, (object?)receipt.ValidatedSql ?? DBNull.Value);
        command.Parameters.AddWithValue("job", NpgsqlDbType.Text, (object?)receipt.AgentJobId ?? DBNull.Value);
        command.Parameters.AddWithValue("attempt", NpgsqlDbType.Integer, (object?)receipt.AgentAttemptNumber ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ScopedPublishedReportVersion>> ReadPublishedReportVersionsAsync(
        EvidenceGrant grant, string? versionRef, string? beforeVersionRef, int limit,
        CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.ReportPackage ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance || limit is < 1 or > 501)
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        var versions = new List<ScopedPublishedReportVersion>();
        var sql = replay is null
            ? "SELECT * FROM report_analysis.read_product_report_versions(@version,@before,@limit)"
            : "SELECT * FROM report_analysis.read_product_replay_report_versions(@replay,@drop,@version,@before,@limit)";
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            if (replay is not null) AddReplaySelection(command, replay.Selection);
            command.Parameters.AddWithValue("version", NpgsqlDbType.Text, (object?)versionRef ?? DBNull.Value);
            command.Parameters.AddWithValue("before", NpgsqlDbType.Text, (object?)beforeVersionRef ?? DBNull.Value);
            command.Parameters.AddWithValue("limit", limit);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                versions.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2),
                    reader.GetFieldValue<DateOnly>(3), reader.GetString(4), reader.GetString(5),
                    reader.GetString(6), reader.GetString(7), reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetString(10),
                    reader.IsDBNull(11) ? null : reader.GetString(11), reader.GetFieldValue<DateTimeOffset>(12)));
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return versions;
    }

    public async Task<StoredPublishedReport?> ReadPublishedReportAsync(EvidenceGrant grant, string versionRef,
        CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.ReportPackage ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance)
        {
            return null;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        StoredPublishedReport? result = null;
        await using (var command = new NpgsqlCommand("""
            SELECT * FROM report_analysis.read_scoped_published_version_with_proposal_sources(@version)
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("version", versionRef);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                result = new(reader.GetString(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4));
                if (await reader.ReadAsync(cancellationToken))
                {
                    result = null;
                }
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return result;
    }

    public async Task<StoredReportEvidence?> ReadReportAsync(EvidenceGrant grant, string reportId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);

        StoredReportEvidence? evidence = null;
        await using (var command = new NpgsqlCommand("""
            SELECT r.evidence_id, p.cutoff, r.query_ids::text, r.numbers::text
            FROM report_evidence.read_scoped_report(@report) r
            JOIN scoped_evidence.projections p ON p.snapshot_id = @snapshot
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("report", reportId);
            command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                var ids = JsonSerializer.Deserialize<string[]>(reader.GetString(2))
                    ?? throw new InvalidDataException("The stored report has no declared query lineage.");
                var numbers = JsonSerializer.Deserialize<JsonElement>(reader.GetString(3));
                evidence = new(reader.GetString(0), reader.GetFieldValue<DateOnly>(1),
                    ids.ToHashSet(StringComparer.Ordinal), numbers);
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return evidence;
    }

    public async Task<StoredReportChartBundle?> ReadChartBundleAsync(EvidenceGrant grant, string reportId,
        CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.ReportPackage ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance)
        {
            return null;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        StoredReportChartBundle? result = null;
        await using (var command = new NpgsqlCommand("""
            SELECT version_ref, evidence_id, policy_version, content_json, content_hash
            FROM report_evidence.read_scoped_chart_bundle(@report)
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("report", reportId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                result = new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                    reader.GetString(3), reader.GetString(4));
                // An ambiguous association must never be selected by arbitrary row order.
                if (await reader.ReadAsync(cancellationToken))
                {
                    result = null;
                }
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return result;
    }

    public async Task<bool> VerifyChartPointsAsync(EvidenceGrant grant, string queryId, ChartSpec chart,
        DateOnly from, DateOnly through, CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance ||
            grant.Request.ScopeId != chart.ScopeRef || grant.Snapshot.Id != chart.SnapshotId ||
            grant.Request.Measure is { } measure && measure != chart.MeasureRef ||
            chart.Series.Length != 1 || chart.Series[0].Points.Length is < 2 or > 2000)
        {
            return false;
        }

        // The trusted typed decimal is serialized as a JSON number for exact PostgreSQL numeric
        // comparison only; the browser representation remains a lossless decimal string.
        var points = JsonSerializer.Serialize(chart.Series[0].Points.Select(p =>
            new { category_id = p.CategoryId, value = p.Value }));
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT kpi.verify_scoped_report_chart_points(@snapshot,@scope,@query,@measure,
                @type,@from,@through,@points)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        command.Parameters.AddWithValue("query", queryId);
        command.Parameters.AddWithValue("measure", chart.MeasureRef);
        command.Parameters.AddWithValue("type", chart.Type);
        command.Parameters.AddWithValue("from", from);
        command.Parameters.AddWithValue("through", through);
        command.Parameters.AddWithValue("points", NpgsqlDbType.Jsonb, points);
        var verified = await command.ExecuteScalarAsync(cancellationToken) is true;
        await transaction.RollbackAsync(cancellationToken);
        return verified;
    }

    public async Task<bool> VerifyQuestionChartRowsAsync(EvidenceGrant grant, string sourceQueryId,
        IReadOnlyList<IReadOnlyDictionary<string, JsonElement>> rows, CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance ||
            grant.Request.Measure is not { } measure || rows.Count is < 1 or > 256)
        {
            return false;
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT kpi.verify_scoped_question_chart_rows(@snapshot,@scope,@source,@measure,@rows)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        command.Parameters.AddWithValue("source", sourceQueryId);
        command.Parameters.AddWithValue("measure", measure);
        command.Parameters.AddWithValue("rows", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(rows));
        var result = await command.ExecuteScalarAsync(cancellationToken) is true;
        await transaction.RollbackAsync(cancellationToken);
        return result;
    }

    public async Task<ScopedReportDefinition?> ReadReportDefinitionAsync(EvidenceGrant grant, string queryId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        ScopedReportDefinition? result = null;
        await using (var command = new NpgsqlCommand("""
            SELECT definition_id, kpi_id, scope_id, name_fa, unit, direction, rule,
                target, warn, crit, display_precision, dependencies
            FROM kpi.read_scoped_report_definition(@query)
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("query", queryId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                result = new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                    reader.GetString(3), reader.GetString(4), reader.GetInt32(5), reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetDecimal(7),
                    reader.IsDBNull(8) ? null : reader.GetDecimal(8),
                    reader.IsDBNull(9) ? null : reader.GetDecimal(9),
                    reader.IsDBNull(10) ? null : reader.GetInt32(10), reader.GetFieldValue<string[]>(11));
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return result;
    }

    public async Task<bool> HasReportQueryCheckAsync(EvidenceGrant grant, string queryId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT kpi.has_scoped_report_query_check(@query)", connection, transaction);
        command.Parameters.AddWithValue("query", queryId);
        var verified = await command.ExecuteScalarAsync(cancellationToken) is true;
        await transaction.RollbackAsync(cancellationToken);
        return verified;
    }

    public async Task<decimal?> ReadPopulationPeriodAsync(EvidenceGrant grant, RegisteredMetricSelection selection,
        string sourceQueryId, CancellationToken token)
    {
        if (!selection.IsValid() || grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance || selection.Measures.Count != 1 ||
            grant.Request.Measure != selection.Measures[0] || grant.Request.ScopeId != selection.ScopeId ||
            (selection.DimensionType is null) != (selection.DimensionValue is null) ||
            selection.PeriodEnd.DayNumber - selection.PeriodStart.DayNumber is < 1 or > 30)
        {
            return null;
        }
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        var sql = selection.PeriodEnd.DayNumber - selection.PeriodStart.DayNumber >= 20
            ? "SELECT kpi.read_scoped_long_period_population(@snapshot,@scope,@measure,@query,@from,@through,@dimension_type,@dimension_value)"
            : "SELECT kpi.read_scoped_period_population(@snapshot,@scope,@measure,@query,@from,@through,@dimension_type,@dimension_value)";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", selection.ScopeId);
        command.Parameters.AddWithValue("measure", selection.Measures[0]);
        command.Parameters.AddWithValue("query", sourceQueryId);
        command.Parameters.AddWithValue("from", selection.PeriodStart);
        command.Parameters.AddWithValue("through", selection.PeriodEnd);
        command.Parameters.AddWithValue("dimension_type", NpgsqlDbType.Text, (object?)selection.DimensionType ?? DBNull.Value);
        command.Parameters.AddWithValue("dimension_value", NpgsqlDbType.Text, (object?)selection.DimensionValue ?? DBNull.Value);
        var value = await command.ExecuteScalarAsync(token);
        await transaction.RollbackAsync(token);
        return value is decimal amount ? amount : null;
    }

    public async Task<decimal?> ReadPeriodRevenueAsync(EvidenceGrant grant, RegisteredMetricSelection selection,
        string sourceQueryId, CancellationToken cancellationToken)
    {
        if (!selection.IsValid() || grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance || selection.Measures.Count != 1 ||
            grant.Request.Measure != selection.Measures[0] || grant.Request.ScopeId != selection.ScopeId ||
            selection.DimensionType is not null || selection.DimensionValue is not null ||
            selection.PeriodEnd.DayNumber - selection.PeriodStart.DayNumber >= 30)
        {
            return null;
        }
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT kpi.read_scoped_dashboard_period_revenue(@snapshot,@scope,@measure,@query,@from,@through)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", selection.ScopeId);
        command.Parameters.AddWithValue("measure", selection.Measures[0]);
        command.Parameters.AddWithValue("query", sourceQueryId);
        command.Parameters.AddWithValue("from", selection.PeriodStart);
        command.Parameters.AddWithValue("through", selection.PeriodEnd);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        await transaction.RollbackAsync(cancellationToken);
        return value is decimal amount ? amount : null;
    }

    public async Task<string?> ReadPeriodAggregationAsync(EvidenceGrant grant,
        IReadOnlyList<string> queryIds, CancellationToken cancellationToken)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance ||
            grant.Request.Measure is not { } measure || queryIds.Count is < 1 or > 40)
        {
            return null;
        }
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT kpi.read_scoped_period_aggregation(@snapshot,@scope,@measure,@queries)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        command.Parameters.AddWithValue("measure", measure);
        command.Parameters.AddWithValue("queries", queryIds.Distinct(StringComparer.Ordinal).ToArray());
        var method = await command.ExecuteScalarAsync(cancellationToken) as string;
        await transaction.RollbackAsync(cancellationToken);
        return method;
    }

    public async Task<IReadOnlyList<VerifiedMetricEvidence>> ReadVerifiedMetricHistoryAsync(EvidenceGrant grant,
        RegisteredMetricSelection selection, CancellationToken cancellationToken)
    {
        if (!selection.IsValid() || grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance ||
            grant.Request.ScopeId != selection.ScopeId ||
            grant.Request.Measure is { } measure && (selection.Measures.Count != 1 || selection.Measures[0] != measure))
        {
            return [];
        }

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        var results = new List<VerifiedMetricEvidence>();
        var sql = selection.DashboardRead
            ? "SELECT * FROM kpi.read_scoped_dashboard_history_page(@snapshot,@scope,@measures,@period_start,@period_end,@dimension_type,@dimension_value,@limit,@before,@after_dimension)"
            : "SELECT * FROM kpi.read_scoped_verified_metric_history(@snapshot,@scope,@measures,@period_start,@period_end,@dimension_type,@dimension_value,@limit)";
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
            command.Parameters.AddWithValue("scope", selection.ScopeId);
            command.Parameters.AddWithValue("measures", selection.Measures.ToArray());
            command.Parameters.AddWithValue("period_start", selection.PeriodStart);
            command.Parameters.AddWithValue("period_end", selection.PeriodEnd);
            command.Parameters.AddWithValue("dimension_type", NpgsqlDbType.Text,
                (object?)selection.DimensionType ?? DBNull.Value);
            command.Parameters.AddWithValue("dimension_value", NpgsqlDbType.Text,
                (object?)selection.DimensionValue ?? DBNull.Value);
            command.Parameters.AddWithValue("limit", selection.Limit + 1);
            if (selection.DashboardRead)
            {
                command.Parameters.AddWithValue("before", NpgsqlDbType.Date, (object?)selection.BeforePeriod ?? DBNull.Value);
                command.Parameters.AddWithValue("after_dimension", NpgsqlDbType.Text, (object?)selection.AfterDimensionValue ?? DBNull.Value);
            }
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var number = new ReportEvidenceNumber(reader.GetString(0), reader.GetString(1),
                    reader.GetFieldValue<DateOnly>(2), reader.GetDecimal(5), reader.GetString(6),
                    reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4));
                var metric = new AuthorizedReportMetric(ReportMetricProjection.StableId(grant.Snapshot, number),
                    number.ScopeId, number.Measure, number.Period, number.DimensionType, number.DimensionValue,
                    number.Value, number.SourceQueryId, reader.GetString(7), reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetInt32(9), reader.GetString(10));
                results.Add(new(metric, reader.GetFieldValue<string[]>(11)));
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return results;
    }

    public async Task<IReadOnlyList<NativePreviewPoint>> ReadNativePreviewAsync(EvidenceGrant grant,
        string canonicalSql, DateOnly from, DateOnly through, CancellationToken token)
    {
        try
        {
            return await ReadNativePreviewCoreAsync(grant, canonicalSql, from, through, token);
        }
        catch (PostgresException exception) when (exception.SqlState == "57014" && !token.IsCancellationRequested)
        {
            throw new NativePreviewTimeoutException(exception);
        }
    }

    private async Task<IReadOnlyList<NativePreviewPoint>> ReadNativePreviewCoreAsync(EvidenceGrant grant,
        string canonicalSql, DateOnly from, DateOnly through, CancellationToken token)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance || from > through ||
            through.DayNumber - from.DayNumber > 30)
        {
            return [];
        }
        var plan = NativeKpiSql.Parse(canonicalSql, grant.Request.ScopeId);
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, tx, grant, useReaderRole: false, token);
        await using (var settings = new NpgsqlCommand("SET LOCAL statement_timeout = '5s'", connection, tx))
            await settings.ExecuteNonQueryAsync(token);
        var result = new List<NativePreviewPoint>();
        await using (var command = new NpgsqlCommand("""
            SELECT period,value FROM kpi.preview_native_daily(@snapshot,@scope,@sql,@from,@through)
            """, connection, tx))
        {
            command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
            command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
            command.Parameters.AddWithValue("sql", plan.Sql);
            command.Parameters.AddWithValue("from", from);
            command.Parameters.AddWithValue("through", through);
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                result.Add(new(reader.GetFieldValue<DateOnly>(0), reader.IsDBNull(1) ? null :
                    reader.GetDecimal(1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
        }
        await tx.RollbackAsync(token);
        return result;
    }

    public async Task<IReadOnlyList<DashboardCatalogEntry>> ReadDashboardCatalogAsync(EvidenceGrant grant,
        CancellationToken token)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance)
            throw new UnauthorizedAccessException("Dashboard catalog requires a metrics grant.");
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, tx, grant, useReaderRole: false, token);
        var items = new List<DashboardCatalogEntry>();
        await using (var command = new NpgsqlCommand("""
            SELECT * FROM kpi.read_scoped_dashboard_catalog(@snapshot,@scope)
            """, connection, tx))
        {
            command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
            command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
            await using var reader = await command.ExecuteReaderAsync(token);
            string? Optional(int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
            while (await reader.ReadAsync(token))
                items.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                    reader.GetString(3), reader.GetInt32(4), reader.GetString(5), reader.GetString(6),
                    Optional(7), Optional(8), Optional(9),
                    reader.IsDBNull(10) ? null : reader.GetFieldValue<DateOnly>(10),
                    Optional(11), Optional(12), reader.GetString(13), Optional(14), Optional(15), Optional(16)));
        }
        await tx.RollbackAsync(token);
        return items;
    }

    public async Task<JsonElement> ReadHomeReviewAsync(EvidenceGrant grant, DateOnly[] eligibleDates, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("SELECT kpi.read_home_review(@snapshot,@scope,@eligible)::text",
            connection, transaction);
        command.Parameters.AddWithValue("eligible", eligibleDates);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        return await command.ExecuteScalarAsync(token) is string json
            ? JsonSerializer.Deserialize<JsonElement>(json)
            : throw new InvalidDataException("Missing or ambiguous Home review.");
    }

    public async Task<HomeHealthCounts> ReadHomeHealthCountsAsync(EvidenceGrant grant, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("""
            SELECT * FROM kpi.read_scoped_home_health(@snapshot, @scope)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
        {
            throw new UnauthorizedAccessException("Home health counts require a scoped health grant.");
        }

        var counts = new HomeHealthCounts(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2),
            reader.GetInt32(3), reader.GetInt32(4));
        if (counts.Catalog > MaximumRows || counts.Catalog != counts.DistinctKpis)
        {
            throw new InvalidDataException("Home health catalog exceeds its bound or is ambiguous.");
        }

        return counts;
    }

    public async Task<(ArchiveReference? Units, ArchiveReference? Teams)> ReadHomeHealthLabelSourcesAsync(
        EvidenceGrant rootGrant, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, rootGrant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("""
            SELECT source_name, sha256, object_size FROM snapshots.read_home_health_label_sources(@snapshot, @scope)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", rootGrant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", rootGrant.Request.ScopeId);
        await using var reader = await command.ExecuteReaderAsync(token);
        ArchiveReference? units = null;
        ArchiveReference? teams = null;
        while (await reader.ReadAsync(token))
        {
            var reference = new ArchiveReference(reader.GetString(1), reader.GetInt64(2));
            switch (reader.GetString(0))
            {
                case "Units": units = reference; break;
                case "Teams": teams = reference; break;
            }
        }

        return (units, teams);
    }

    public async Task<HomeSignalSource?> ReadHomeSignalSourceAsync(EvidenceGrant grant, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("""
            SELECT cutoff,candidate::text,evidence::text
            FROM report_evidence.read_scoped_home_signals(@snapshot)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new(reader.GetFieldValue<DateOnly>(0), JsonSerializer.Deserialize<JsonElement>(reader.GetString(1)),
                JsonSerializer.Deserialize<JsonElement>(reader.GetString(2)))
            : null;
    }

    internal async Task<IReadOnlyList<StoredHomeAssessment>> ReadHomeAssessmentsAsync(EvidenceGrant grant,
        HomeAssessmentKey key, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("""
            SELECT assessment_id,snapshot_id,evaluated_through,status,recorded_at,assessment::text
            FROM decision_follow_up.read_scoped_home_impact(@snapshot,@scope,@decision,@execution,@anchor,
                @recorded,@duration,@through)
            ORDER BY evaluated_through DESC,recorded_at DESC,assessment_id
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        command.Parameters.AddWithValue("decision", key.DecisionId);
        command.Parameters.AddWithValue("execution", key.ExecutionRef);
        command.Parameters.AddWithValue("anchor", key.Anchor);
        command.Parameters.AddWithValue("recorded", key.RecordedOn);
        command.Parameters.AddWithValue("duration", key.Duration);
        command.Parameters.AddWithValue("through", key.Through);
        await using var reader = await command.ExecuteReaderAsync(token);
        var rows = new List<StoredHomeAssessment>();
        while (await reader.ReadAsync(token))
        {
            rows.Add(new(reader.GetString(0), grant.Snapshot with { Id = reader.GetString(1) },
                reader.GetFieldValue<DateOnly>(2), reader.GetString(3), reader.GetFieldValue<DateTimeOffset>(4),
                JsonSerializer.Deserialize<StoredHomeAssessmentData>(reader.GetString(5)) ??
                    throw new InvalidDataException("A stored decision assessment is empty.")));
        }
        return rows;
    }

    internal async Task<IReadOnlyDictionary<Guid, StoredHomeAssessmentSummary>> ReadHomeImpactSummariesAsync(
        EvidenceGrant grant, HomeAssessmentKey[] keys, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("""
            SELECT k.id,a.assessment_id,a.snapshot_id,a.evaluated_through,a.status,a.recorded_at,
                t."TargetQueryId",t."Baseline",t."Observed",t."TargetMet"
            FROM unnest(@ids,@executions,@anchors,@recorded,@durations,@through)
                k(id,execution,anchor,recorded,duration,through)
            CROSS JOIN LATERAL (
                SELECT assessment_id,snapshot_id,evaluated_through,status,recorded_at,assessment
                FROM decision_follow_up.read_scoped_home_impact(@snapshot,@scope,k.id,k.execution,k.anchor,
                    k.recorded,k.duration,k.through)
                ORDER BY evaluated_through DESC,recorded_at DESC,assessment_id LIMIT 1
            ) a
            CROSS JOIN LATERAL jsonb_to_record(a.assessment) AS t(
                "TargetQueryId" text,"Baseline" numeric,"Observed" numeric,"TargetMet" boolean)
            """, connection, transaction);
        command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        command.Parameters.AddWithValue("ids", keys.Select(key => key.DecisionId).ToArray());
        command.Parameters.AddWithValue("executions", keys.Select(key => key.ExecutionRef).ToArray());
        command.Parameters.AddWithValue("anchors", keys.Select(key => key.Anchor).ToArray());
        command.Parameters.AddWithValue("recorded", keys.Select(key => key.RecordedOn).ToArray());
        command.Parameters.AddWithValue("durations", keys.Select(key => key.Duration).ToArray());
        command.Parameters.AddWithValue("through", keys.Select(key => key.Through).ToArray());
        await using var reader = await command.ExecuteReaderAsync(token);
        var results = new Dictionary<Guid, StoredHomeAssessmentSummary>();
        while (await reader.ReadAsync(token))
        {
            var assessment = new DecisionAssessmentSummary(reader.GetString(1), grant.Snapshot with { Id = reader.GetString(2) },
                reader.GetFieldValue<DateOnly>(3), reader.GetFieldValue<DateTimeOffset>(5), reader.GetString(4));
            results.Add(reader.GetGuid(0), new(assessment, reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetDecimal(7), reader.IsDBNull(8) ? null : reader.GetDecimal(8),
                reader.IsDBNull(9) ? null : reader.GetBoolean(9)));
        }
        return results;
    }

    internal async Task<IReadOnlyDictionary<string, ScopedReportDefinition>> ReadVerifiedImpactDefinitionsAsync(
        EvidenceGrant grant, string[] queryIds, CancellationToken token)
    {
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, token);
        await using var command = new NpgsqlCommand("""
            SELECT q.id,d.definition_id,d.kpi_id,d.scope_id,d.name_fa,d.unit,d.direction,d.rule,
                d.target,d.warn,d.crit,d.display_precision,d.dependencies
            FROM unnest(@queries) q(id)
            CROSS JOIN LATERAL kpi.read_scoped_report_definition(q.id) d
            WHERE d.scope_id=@scope AND kpi.has_scoped_report_query_check(q.id)
            """, connection, transaction);
        command.Parameters.AddWithValue("queries", queryIds);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        await using var reader = await command.ExecuteReaderAsync(token);
        var definitions = new Dictionary<string, ScopedReportDefinition>(StringComparer.Ordinal);
        while (await reader.ReadAsync(token))
        {
            definitions.Add(reader.GetString(0), new(reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), reader.GetString(5), reader.GetInt32(6), reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetDecimal(8), reader.IsDBNull(9) ? null : reader.GetDecimal(9),
                reader.IsDBNull(10) ? null : reader.GetDecimal(10), reader.IsDBNull(11) ? null : reader.GetInt32(11),
                reader.GetFieldValue<string[]>(12)));
        }
        return definitions;
    }

    public async Task<bool> HasCalendarWeekObservationsAsync(EvidenceGrant grant, CalendarWeekSelection week,
        CancellationToken token)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics || grant.Request.Purpose != EvidencePurpose.MonitorPerformance)
        {
            throw new UnauthorizedAccessException("Calendar week observation checks require a metric grant.");
        }
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: true, token);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM scoped_evidence.metric_history
                WHERE scope_id = @scope AND period BETWEEN @from AND @through AND value IS NOT NULL)
            OR EXISTS (
                SELECT 1 FROM scoped_evidence.metrics
                WHERE scope_id = @scope AND period BETWEEN @from AND @through AND value IS NOT NULL)
            """, connection, transaction);
        command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        command.Parameters.AddWithValue("from", week.From);
        command.Parameters.AddWithValue("through", week.Through);
        var result = (bool)(await command.ExecuteScalarAsync(token)
            ?? throw new InvalidDataException("PostgreSQL did not return calendar week observation coverage."));
        await transaction.RollbackAsync(token);
        return result;
    }

    public async Task<IReadOnlyList<ScopedMetricDimension>> ReadQuestionDimensionsAsync(EvidenceGrant grant,
        DateOnly cutoff, int limit, CancellationToken token)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance)
        {
            throw new UnauthorizedAccessException("Question dimension discovery requires a metrics grant.");
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, MaximumRows);

        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: true, token);
        var dimensions = new List<ScopedMetricDimension>();
        await using (var command = new NpgsqlCommand("""
            SELECT DISTINCT measure COLLATE "C", dimension_type COLLATE "C"
            FROM scoped_evidence.metric_history
            WHERE scope_id = @scope AND period BETWEEN @cutoff - 29 AND @cutoff
              AND dimension_type IS NOT NULL
            ORDER BY 1, 2 LIMIT @limit
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
            command.Parameters.AddWithValue("cutoff", cutoff);
            command.Parameters.AddWithValue("limit", limit);
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                dimensions.Add(new(reader.GetString(0), reader.GetString(1)));
            }
        }
        await transaction.RollbackAsync(token);
        return dimensions;
    }

    public async Task<IReadOnlyList<NativeCatalogEntry>> ReadNativeCatalogAsync(EvidenceGrant grant,
        string? after, int limit, CancellationToken token)
    {
        if (grant.Request.Resource != EvidenceResource.Metrics ||
            grant.Request.Purpose != EvidencePurpose.MonitorPerformance || limit is < 1 or > 11)
        {
            return [];
        }
        await using var connection = await dataSource.OpenConnectionAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await BindGrantAsync(connection, tx, grant, useReaderRole: false, token);
        var rows = new List<NativeCatalogEntry>();
        await using (var command = new NpgsqlCommand("""
            SELECT * FROM kpi.read_scoped_native_catalog(@snapshot,@scope,@after,@limit)
            """, connection, tx))
        {
            command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
            command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
            command.Parameters.AddWithValue("after", NpgsqlDbType.Text, (object?)after ?? DBNull.Value);
            command.Parameters.AddWithValue("limit", limit);
            await using var r = await command.ExecuteReaderAsync(token);
            string? Number(int i) => r.IsDBNull(i) ? null : r.GetDecimal(i).ToString(System.Globalization.CultureInfo.InvariantCulture);
            while (await r.ReadAsync(token))
            {
                rows.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                    r.IsDBNull(4)?null:r.GetInt32(4), Number(5), Number(6), Number(7)));
            }
        }
        await tx.RollbackAsync(token);
        return rows;
    }

    public async Task<StoredCanonicalReport?> ReadCanonicalAsync(EvidenceGrant grant, string reportId,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        StoredCanonicalReport? result = null;
        await using (var command = new NpgsqlCommand("""
            SELECT result_id, report_day, cutoff, candidate::text, evidence::text
            FROM report_evidence.read_scoped_canonical(@report)
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("report", reportId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                result = new(reader.GetString(0), reader.GetInt32(1), reader.GetFieldValue<DateOnly>(2),
                    JsonSerializer.Deserialize<JsonElement>(reader.GetString(3)),
                    JsonSerializer.Deserialize<JsonElement>(reader.GetString(4)));
                if (await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidDataException("A scoped report identity resolved to multiple canonical sources.");
                }
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<ReportWorkflowReference>> ReadWorkflowReferencesAsync(EvidenceGrant grant,
        string reportId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);

        var references = new List<ReportWorkflowReference>();
        await using (var command = new NpgsqlCommand("""
            SELECT observation_id, workflow_id, stage
            FROM report_evidence.read_scoped_workflow_references(@report)
            ORDER BY workflow_id, stage, observation_id LIMIT @limit
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("report", reportId);
            command.Parameters.AddWithValue("limit", MaximumRows + 1);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (references.Count == MaximumRows)
                {
                    throw new InvalidDataException("The report workflow reference limit was exceeded.");
                }

                references.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return references;
    }

    public async Task RecordCommandAsync(CommandReceipt receipt, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO scoped_evidence.command_receipts
                (command_record_id, manager_id, snapshot_id, organization_version, policy_version, command_kind,
                 purpose, scope_id, resource_id, outcome, command_id, trace_id)
            VALUES (@record, @manager, @snapshot, @organization, @policy, @kind, @purpose, @scope, @resource,
                @outcome, @command, @trace)
            """);
        command.Parameters.AddWithValue("record", receipt.CommandRecordId);
        command.Parameters.AddWithValue("manager", receipt.ManagerId);
        command.Parameters.AddWithValue("snapshot", receipt.Snapshot.Id);
        command.Parameters.AddWithValue("organization", receipt.Snapshot.OrganizationVersion);
        command.Parameters.AddWithValue("policy", receipt.Snapshot.PolicyVersion);
        command.Parameters.AddWithValue("kind", CommandKindName(receipt.Request.Kind));
        command.Parameters.AddWithValue("purpose", CommandPurposeName(receipt.Request.Purpose));
        command.Parameters.AddWithValue("scope", receipt.Request.ScopeId);
        command.Parameters.AddWithValue("resource", receipt.Request.ResourceId);
        command.Parameters.AddWithValue("outcome", receipt.Outcome);
        command.Parameters.AddWithValue("command", receipt.CommandId);
        command.Parameters.AddWithValue("trace", receipt.TraceId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<ArchiveReference?> ReadPinnedAsync(EvidenceGrant grant, string referenceName,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await BindGrantAsync(connection, transaction, grant, useReaderRole: false, cancellationToken);
        ArchiveReference? reference = null;
        await using (var command = new NpgsqlCommand("""
            SELECT sha256, object_size FROM snapshots.read_evidence_reference(@snapshot, @name)
            """, connection, transaction))
        {
            command.Parameters.AddWithValue("snapshot", grant.Snapshot.Id);
            command.Parameters.AddWithValue("name", referenceName);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                reference = new(reader.GetString(0), reader.GetInt64(1));
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return reference;
    }

    private static string CommandKindName(CommandKind kind) => kind switch
    {
        CommandKind.ManagerPriority => "manager-priority",
        CommandKind.KpiThreshold => "kpi-threshold",
        CommandKind.OrganizationRevision => "organization-revision",
        _ => "unknown"
    };

    private static string CommandPurposeName(CommandPurpose purpose) => purpose switch
    {
        CommandPurpose.ConfigureManagement => "configure-management",
        _ => "unknown"
    };

    private static async Task BindGrantAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        EvidenceGrant grant, bool useReaderRole, CancellationToken cancellationToken)
    {        const string bindSql = """
            INSERT INTO scoped_evidence.request_grants
                (snapshot_id, policy_version, organization_version, manager_id, resource, purpose, scope_id)
            VALUES (@snapshot, @policy, @organization, @manager, @resource, @purpose, @scope);
            SET LOCAL statement_timeout = '10s';
            SET LOCAL search_path = pg_catalog;
            """;
        var sql = useReaderRole ? bindSql + "\nSET LOCAL ROLE orgpilot_scoped_evidence_reader;" : bindSql;
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        AddScope(command, grant.ManagerId, grant.Snapshot, grant.Request);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string AdHocSql(AdHocEvidenceQuery statement)
    {
        var columns = string.Join(", ", statement.Columns);
        return $"SELECT to_jsonb(r)::text FROM (SELECT {columns} FROM scoped_evidence.{statement.Relation} " +
            $"WHERE {AdHocConditions(statement)} ORDER BY {columns} LIMIT @limit) AS r";
    }

    private static string MetricPeriodEndpointSql(AdHocEvidenceQuery statement)
    {
        var historical = statement.Relation == "metric_history";
        const string fields = "measure, period, value, source_query_id";
        var dimensions = historical ? ", dimension_type, dimension_value" : "";
        var scopedSeries = historical && !statement.Filters.Any(filter =>
            filter.Column is "dimension_type" or "dimension_value") ? " AND dimension_type IS NULL" : "";
        // Scan the full filtered period, keeping only source rows for each series' endpoints.
        // This does not re-aggregate a KPI or require its value history to fit into the answer.
        return $"""
            SELECT to_jsonb(r)::text FROM (
                SELECT {fields}{dimensions}, observations FROM (
                    SELECT {fields}{dimensions},
                        count(*) OVER (PARTITION BY measure, source_query_id{dimensions}) AS observations,
                        row_number() OVER (PARTITION BY measure, source_query_id{dimensions} ORDER BY period) AS position
                    FROM scoped_evidence.{statement.Relation}
                    WHERE {AdHocConditions(statement)} AND value IS NOT NULL {scopedSeries}
                ) AS series
                WHERE position = 1 OR position = observations
                ORDER BY measure, period, source_query_id{dimensions} LIMIT @limit
            ) AS r
            """;
    }

    private static string AdHocConditions(AdHocEvidenceQuery statement)
    {
        var conditions = statement.Relation is "metrics" or "metric_history" or "sales_target" or "workload_totals"
            ? "scope_id = @scope"
            : "true";
        for (var index = 0; index < statement.Filters.Count; index++)
        {
            var filter = statement.Filters[index];
            conditions += $" AND {filter.Column} {filter.Operator} @filter{index}";
        }

        return conditions;
    }

    private static void AddReadParameters(NpgsqlCommand command, EvidenceGrant grant, AdHocEvidenceQuery? statement)
    {
        command.Parameters.AddWithValue("limit", MaximumRows + 1);
        if (statement is null && grant.Request.Resource == EvidenceResource.Metrics)
        {
            command.Parameters.AddWithValue("measure", NpgsqlDbType.Text, (object?)grant.Request.Measure ?? DBNull.Value);
        }

        if (statement?.Relation is "metrics" or "metric_history" or "sales_target" or "workload_totals")
        {
            command.Parameters.AddWithValue("scope", grant.Request.ScopeId);
        }

        if (statement is null)
        {
            return;
        }

        for (var index = 0; index < statement.Filters.Count; index++)
        {
            command.Parameters.AddWithValue($"filter{index}", statement.Filters[index].Value);
        }
    }

    private static string RegisteredSql(EvidenceResource resource) => resource switch
    {
        EvidenceResource.Metrics => """
            SELECT to_jsonb(m)::text FROM scoped_evidence.metrics m
            WHERE @measure IS NULL OR m.measure = @measure ORDER BY m.period, m.measure LIMIT @limit
            """,
        EvidenceResource.SalesTarget => """
            SELECT to_jsonb(m)::text FROM scoped_evidence.sales_target m ORDER BY m.period, m.measure LIMIT @limit
            """,
        EvidenceResource.Workflow => """
            SELECT to_jsonb(w)::text FROM scoped_evidence.workflows w ORDER BY w.workflow_id, w.stage LIMIT @limit
            """,
        EvidenceResource.WorkloadTotals => """
            SELECT to_jsonb(m)::text FROM scoped_evidence.workload_totals m ORDER BY m.period LIMIT @limit
            """,
        EvidenceResource.Workload => """
            SELECT to_jsonb(w)::text FROM scoped_evidence.workload w ORDER BY w.member_id LIMIT @limit
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(resource))
    };

    private static void AddScope(NpgsqlCommand command, string manager, EvidenceSnapshot snapshot, EvidenceRequest request)
    {
        command.Parameters.AddWithValue("manager", manager);
        command.Parameters.AddWithValue("snapshot", snapshot.Id);
        command.Parameters.AddWithValue("organization", snapshot.OrganizationVersion);
        command.Parameters.AddWithValue("policy", snapshot.PolicyVersion);
        command.Parameters.AddWithValue("scope", request.ScopeId);
        command.Parameters.AddWithValue("resource", request.Resource switch
        {
            EvidenceResource.Metrics => "metrics",
            EvidenceResource.Workflow => "workflow",
            EvidenceResource.Workload => "workload",
            EvidenceResource.WorkloadTotals => "workload-totals",
            EvidenceResource.SalesTarget => "sales-target",
            EvidenceResource.ReportPackage => "report-package",
            EvidenceResource.DecisionEffects => "decision-effects",
            EvidenceResource.ArchiveReference => "archive-reference",
            EvidenceResource.HomeHealth => "home-health",
            _ => "unknown"
        });
        command.Parameters.AddWithValue("purpose", request.Purpose switch
        {
            EvidencePurpose.MonitorPerformance => "monitor-performance",
            EvidencePurpose.MonitorWorkflows => "monitor-workflows",
            EvidencePurpose.ManageWorkload => "manage-workload",
            _ => "unknown"
        });
    }
}
