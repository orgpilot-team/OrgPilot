using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed class PostgreSqlScopedQuery(NpgsqlDataSource dataSource) : IScopedQueryPort
{
    private const int MaximumRows = 256;

    internal async Task<EvidenceProjection?> ReadLatestProjectionAsync(CancellationToken cancellationToken)
    {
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

    public async Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var bind = new NpgsqlCommand("""
            INSERT INTO scoped_evidence.request_grants
                (snapshot_id, policy_version, organization_version, manager_id, resource, purpose, scope_id)
            VALUES (@snapshot, @policy, @organization, @manager, @resource, @purpose, @scope);
            SET LOCAL ROLE orgpilot_scoped_evidence_reader;
            SET LOCAL statement_timeout = '10s';
            """, connection, transaction))
        {
            AddScope(bind, grant.ManagerId, grant.Snapshot, grant.Request);
            await bind.ExecuteNonQueryAsync(cancellationToken);
        }

        var rows = new List<JsonElement>();
        await using (var command = new NpgsqlCommand(RegisteredSql(grant.Request.Resource), connection, transaction))
        {
            command.Parameters.AddWithValue("limit", MaximumRows + 1);
            if (grant.Request.Resource == EvidenceResource.Metrics)
            {
                command.Parameters.AddWithValue("measure", NpgsqlDbType.Text, (object?)grant.Request.Measure ?? DBNull.Value);
            }

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count == MaximumRows)
                {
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

    public async Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO scoped_evidence.read_receipts (query_id, manager_id, snapshot_id, organization_version,
                policy_version, resource, purpose, scope_id, measure, outcome, result_hash, trace_id)
            VALUES (@id, @manager, @snapshot, @organization, @policy, @resource, @purpose, @scope, @measure,
                @outcome, @hash, @trace)
            """);
        AddScope(command, receipt.ManagerId, receipt.Snapshot, receipt.Request);
        command.Parameters.AddWithValue("id", receipt.QueryId);
        command.Parameters.AddWithValue("outcome", receipt.Outcome);
        command.Parameters.AddWithValue("measure", NpgsqlDbType.Text, (object?)receipt.Request.Measure ?? DBNull.Value);
        command.Parameters.AddWithValue("hash", receipt.ResultHash);
        command.Parameters.AddWithValue("trace", receipt.TraceId);
        await command.ExecuteNonQueryAsync(cancellationToken);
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
