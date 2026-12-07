using Npgsql;
using NpgsqlTypes;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed class PostgreSqlSignalDispositionStore(NpgsqlDataSource source)
{
    internal async Task<SignalDispositionRecord> AppendAsync(SignalDispositionRecord record,
        CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO decision_follow_up.signal_dispositions
                (command_id, episode_id, scope_id, organization_version, actor_id, action, recipient_id, recorded_at)
            VALUES (@command, @episode, @scope, @organization, @actor, @action, @recipient, @recorded)
            ON CONFLICT (command_id) DO NOTHING
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("command", record.CommandId);
            insert.Parameters.AddWithValue("episode", record.EpisodeId);
            insert.Parameters.AddWithValue("scope", record.ScopeId);
            insert.Parameters.AddWithValue("organization", record.OrganizationVersion);
            insert.Parameters.AddWithValue("actor", record.ActorId);
            insert.Parameters.AddWithValue("action", record.Action.ToString());
            insert.Parameters.AddWithValue("recipient", NpgsqlDbType.Text, (object?)record.RecipientId ?? DBNull.Value);
            insert.Parameters.AddWithValue("recorded", record.RecordedAt.ToUniversalTime());
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        SignalDispositionRecord saved;
        await using (var read = new NpgsqlCommand("""
            SELECT episode_id, scope_id, organization_version, action, actor_id, recipient_id, recorded_at
            FROM decision_follow_up.signal_dispositions WHERE command_id = @command
            """, connection, transaction))
        {
            read.Parameters.AddWithValue("command", record.CommandId);
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The saved signal disposition was not found.");
            }

            saved = new(reader.GetString(0), reader.GetString(1), reader.GetString(2), record.CommandId,
                Enum.Parse<SignalDispositionAction>(reader.GetString(3)), reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetFieldValue<DateTimeOffset>(6));
        }

        if (saved != record with { RecordedAt = saved.RecordedAt })
        {
            throw new InvalidOperationException("The signal disposition command ID was reused with different input.");
        }

        await transaction.CommitAsync(cancellationToken);
        return saved;
    }
}
