using Npgsql;
using NpgsqlTypes;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Audit rows are append-only. The table is under FORCE ROW LEVEL SECURITY with no SELECT policy,
// so the application can write an event and cannot read, edit or delete one afterwards.
internal sealed class PostgreSqlAuditStore(NpgsqlDataSource dataSource) : IAuditStore
{
    public async Task AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            INSERT INTO scoped_evidence.audit_events
                (event_kind, manager_id, snapshot_id, organization_version, policy_version, resource, purpose,
                 scope_id, outcome, result_hash, command_id, question_id, validated_sql, trace_id, parent_trace_id)
            VALUES (@kind, @manager, @snapshot, @organization, @policy, @resource, @purpose, @scope, @outcome,
                @hash, @command, @question, @sql, @trace, @parent)
            """);
        command.Parameters.AddWithValue("kind", KindName(auditEvent.Kind));
        command.Parameters.AddWithValue("manager", auditEvent.ManagerId);
        command.Parameters.AddWithValue("snapshot", auditEvent.SnapshotId);
        command.Parameters.AddWithValue("organization", auditEvent.OrganizationVersion);
        command.Parameters.AddWithValue("policy", auditEvent.PolicyVersion);
        command.Parameters.AddWithValue("resource", auditEvent.Resource);
        command.Parameters.AddWithValue("purpose", auditEvent.Purpose);
        command.Parameters.AddWithValue("scope", auditEvent.ScopeId);
        command.Parameters.AddWithValue("outcome", auditEvent.Outcome);
        command.Parameters.AddWithValue("hash", auditEvent.ResultHash);
        command.Parameters.Add(new NpgsqlParameter("command", NpgsqlDbType.Text) { Value = (object?)auditEvent.CommandId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("question", NpgsqlDbType.Text) { Value = (object?)auditEvent.QuestionId ?? DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter("sql", NpgsqlDbType.Text) { Value = (object?)auditEvent.ValidatedSql ?? DBNull.Value });
        command.Parameters.AddWithValue("trace", auditEvent.TraceId);
        command.Parameters.Add(new NpgsqlParameter("parent", NpgsqlDbType.Text) { Value = (object?)auditEvent.ParentTraceId ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string KindName(AuditEventKind kind) => kind switch
    {
        AuditEventKind.EvidenceRead => "evidence-read",
        AuditEventKind.CommandDecision => "command-decision",
        AuditEventKind.EvidenceDelivery => "evidence-delivery",
        _ => "unknown"
    };
}

