using System.Text.Json;
using Npgsql;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed class PostgreSqlDecisionFollowUpStore(NpgsqlDataSource source)
{
    private sealed record StoredDecision(int Revision, DecisionFollowUp State);

    internal async Task<DecisionFollowUp?> ReadDecisionAsync(Guid id, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT state::text FROM decision_follow_up.decisions WHERE id = @id
            """);
        command.Parameters.AddWithValue("id", id);
        return await command.ExecuteScalarAsync(token) is string state ? Deserialize(state) : null;
    }

    internal async Task<IReadOnlyList<StoredDecisionRevision>> ReadTransitionsAsync(Guid id, DecisionReviewState review,
        int limit, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            WITH revisions AS (
                SELECT h.revision,h.actor_id,h.recorded_at,h.state,
                    lag(h.state->'Review') OVER (ORDER BY h.revision) AS prior_review
                FROM decision_follow_up.history h
                JOIN decision_follow_up.decisions d ON d.id=h.decision_id
                WHERE d.id=@id AND d.state->'Review'=CAST(@review AS jsonb)
            )
            SELECT revision,actor_id,recorded_at,state::text FROM revisions
            WHERE state->'Review' IS DISTINCT FROM prior_review
            ORDER BY revision DESC LIMIT @limit
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("review", JsonSerializer.Serialize(review));
        command.Parameters.AddWithValue("limit", limit);
        await using var reader = await command.ExecuteReaderAsync(token);
        var result = new List<StoredDecisionRevision>();
        while (await reader.ReadAsync(token))
        {
            result.Add(new(reader.GetInt32(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2),
                Deserialize(reader.GetString(3))));
        }
        return result;
    }

    internal async Task<IReadOnlyList<DecisionFollowUp>> ReadAsync(string actor, string[] managedScopes,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT state::text FROM decision_follow_up.decisions
            WHERE author_id = @actor OR assignees @> ARRAY[@actor] OR affected_scopes && @scopes
            ORDER BY changed_at DESC, id
            """);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("scopes", managedScopes);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<DecisionFollowUp>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(Deserialize(reader.GetString(0)));
        }

        return results;
    }

    internal async Task<IReadOnlyDictionary<Guid, DecisionEffectView>> ReadEffectsAsync(
        IReadOnlyDictionary<Guid, (string ScopeId, string ExecutionRef)> keys, DateOnly cutoff,
        CancellationToken cancellationToken)
    {
        var effects = new Dictionary<Guid, DecisionEffectView>();
        if (keys.Count == 0)
        {
            return effects;
        }

        await using var command = source.CreateCommand("""
            SELECT a.decision_id,a.evaluated_through,a.status
            FROM decision_follow_up.effect_assessments a
            JOIN unnest(@decisions,@scopes,@executions) k(id,scope,execution)
              ON a.decision_id = k.id AND a.scope_id = k.scope AND a.execution_ref = k.execution
            WHERE a.evaluated_through <= @cutoff
            ORDER BY a.decision_id,a.evaluated_through DESC,a.recorded_at DESC
            """);
        var inputs = keys.ToArray();
        command.Parameters.AddWithValue("decisions", inputs.Select(pair => pair.Key).ToArray());
        command.Parameters.AddWithValue("scopes", inputs.Select(pair => pair.Value.ScopeId).ToArray());
        command.Parameters.AddWithValue("executions", inputs.Select(pair => pair.Value.ExecutionRef).ToArray());
        command.Parameters.AddWithValue("cutoff", cutoff);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            effects.TryAdd(reader.GetGuid(0), new(reader.GetFieldValue<DateOnly>(1), reader.GetString(2)));
        }

        return effects;
    }

    internal async Task UpdateAsync(Guid id, Guid operation, string actor,
        Func<DecisionFollowUp?, DecisionFollowUp> apply, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var current = await ReadForUpdateAsync(connection, transaction, id, cancellationToken);
        var next = apply(current?.State);
        if (ReferenceEquals(next, current?.State))
        {
            await transaction.CommitAsync(cancellationToken);
            return;
        }

        var revision = (current?.Revision ?? 0) + 1;
        var json = JsonSerializer.Serialize(next);
        var statement = current is null ? """
            INSERT INTO decision_follow_up.decisions (id, author_id, affected_scopes, state, assignees)
            VALUES (@id, @author, @scopes, CAST(@state AS jsonb), @assignees)
            """ : """
            UPDATE decision_follow_up.decisions
            SET state = CAST(@state AS jsonb), assignees = @assignees, revision = @revision,
                changed_at = clock_timestamp()
            WHERE id = @id
            """;
        await using (var write = new NpgsqlCommand(statement, connection, transaction))
        {
            write.Parameters.AddWithValue("id", id);
            write.Parameters.AddWithValue("author", next.AuthorId);
            write.Parameters.AddWithValue("scopes", next.AffectedScopes.ToArray());
            write.Parameters.AddWithValue("assignees", next.Tasks.Select(task => task.Plan.AssigneeId).Distinct().ToArray());
            write.Parameters.AddWithValue("state", json);
            write.Parameters.AddWithValue("revision", revision);
            await write.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var history = new NpgsqlCommand("""
            INSERT INTO decision_follow_up.history (decision_id, revision, actor_id, operation_id, state)
            VALUES (@id, @revision, @actor, @operation, CAST(@state AS jsonb))
            """, connection, transaction);
        history.Parameters.AddWithValue("id", id);
        history.Parameters.AddWithValue("revision", revision);
        history.Parameters.AddWithValue("actor", actor);
        history.Parameters.AddWithValue("operation", operation);
        history.Parameters.AddWithValue("state", json);
        await history.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<StoredDecision?> ReadForUpdateAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid id, CancellationToken cancellationToken)
    {
        // Also serialize the first creation, when there is no decision row to lock.
        await using (var lockCommand = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended('decision:' || CAST(@id AS text), 0))", connection, transaction))
        {
            lockCommand.Parameters.AddWithValue("id", id);
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var read = new NpgsqlCommand("""
            SELECT revision, state::text FROM decision_follow_up.decisions WHERE id = @id
            """, connection, transaction);
        read.Parameters.AddWithValue("id", id);
        await using var reader = await read.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetInt32(0), Deserialize(reader.GetString(1)))
            : null;
    }

    private static DecisionFollowUp Deserialize(string json) =>
        JsonSerializer.Deserialize<DecisionFollowUp>(json) ??
        throw new InvalidDataException("The saved decision state is empty.");
}
