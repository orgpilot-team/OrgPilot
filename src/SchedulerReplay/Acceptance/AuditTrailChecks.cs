using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.Acceptance;

// Proves the Audit Service writes through the application role and that the resulting row is
// append-only: the API role can insert it and cannot read, update or delete it afterwards.
internal static class AuditTrailChecks
{
    internal static async Task RunAsync(string apiConnection, string adminConnection)
    {
        await using var api = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(apiConnection)
        {
            MaxPoolSize = 1
        }.ConnectionString);
        await using var admin = NpgsqlDataSource.Create(adminConnection);
        var store = new PostgreSqlAuditStore(api);
        var service = new AuditService(store);
        var traceId = Guid.NewGuid().ToString("N");
        var snapshotId = "audit-check:" + traceId;
        var passed = 0;

        await service.RecordAsync(new(AuditEventKind.CommandDecision, "M01", snapshotId, "org-check",
            "manager-read-projections-v1", "configuration", "configure-management", "ORG", "authorized", "",
            "command-check", null, null, traceId, null), default);
        await service.RecordAsync(new(AuditEventKind.EvidenceRead, "M02", snapshotId, "org-check",
            "manager-read-projections-v1", "metrics", "monitor-performance", "U_SAL; DROP TABLE x", "available",
            new string('a', 64), null, "Q03", "SELECT scope_id FROM scoped_evidence.metrics", traceId, null), default);

        await using var read = admin.CreateCommand("""
            SELECT event_kind, manager_id, scope_id, trace_id, validated_sql
            FROM scoped_evidence.audit_events WHERE snapshot_id = @snapshot ORDER BY audit_event_id
            """);
        read.Parameters.AddWithValue("snapshot", snapshotId);
        var rows = new List<(string Kind, string Manager, string Scope, string Trace, string? Sql)>();
        await using (var reader = await read.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4)));
            }
        }

        Check(rows.Count == 2, "The Audit Service appends one row per decision");
        Check(rows[0].Kind == "command-decision" && rows[0].Manager == "M01" && rows[0].Trace == traceId,
            "A command decision is recorded with its actor and correlation identifier");
        Check(rows[1].Kind == "evidence-read" && rows[1].Scope == "U_SALDROPTABLEx",
            "An evidence read is recorded with the redacted scope value");
        Check(rows[1].Sql == "SELECT scope_id FROM scoped_evidence.metrics",
            "An approved ad-hoc statement is retained for lineage");

        await ExpectDeniedAsync(api, "SELECT count(*) FROM scoped_evidence.audit_events",
            "The application role cannot read the audit trail");
        await ExpectDeniedAsync(api, "UPDATE scoped_evidence.audit_events SET outcome = 'available'",
            "The application role cannot rewrite an audit event");
        await ExpectDeniedAsync(api, "DELETE FROM scoped_evidence.audit_events",
            "The application role cannot delete an audit event");

        await using var cleanup = admin.CreateCommand("DELETE FROM scoped_evidence.audit_events WHERE snapshot_id = @snapshot");
        cleanup.Parameters.AddWithValue("snapshot", snapshotId);
        await cleanup.ExecuteNonQueryAsync();

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        void Check(bool success, string name)
        {
            if (!success)
            {
                throw new InvalidDataException("Audit trail check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }

    private static async Task ExpectDeniedAsync(NpgsqlDataSource source, string sql, string name)
    {
        try
        {
            await using var command = source.CreateCommand(sql);
            await command.ExecuteNonQueryAsync();
            throw new InvalidDataException("Audit trail check failed: " + name);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            Console.WriteLine("PASS " + name);
        }
    }
}
