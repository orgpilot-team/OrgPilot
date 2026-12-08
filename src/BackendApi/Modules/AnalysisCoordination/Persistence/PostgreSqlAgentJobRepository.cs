using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

internal sealed class PostgreSqlAgentJobRepository(NpgsqlDataSource dataSource) : IAgentJobRepository
{
    public async Task<IReadOnlyList<string>> CommitAsync(IReadOnlyList<PreparedAgentJob> jobs,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var committed = new List<string>(jobs.Count);
        foreach (var job in jobs)
        {
            var enqueue = job.JobType switch
            {
                "AnswerManagerQuestion" => "agent_jobs.enqueue_question",
                "AnalyzeDocument" => "agent_jobs.enqueue_document",
                _ => "agent_jobs.enqueue"
            };
            await using var command = new NpgsqlCommand($"""
                SELECT {enqueue}(@job_id, @job_type, @run_id, @logical_key, @input_ref,
                    @context, @deadline, @trace_id, @dependencies)
                """, connection, transaction);
            command.Parameters.AddWithValue("job_id", job.JobId);
            command.Parameters.AddWithValue("job_type", job.JobType);
            command.Parameters.AddWithValue("run_id", NpgsqlDbType.Text, (object?)job.RunId ?? DBNull.Value);
            command.Parameters.AddWithValue("logical_key", job.LogicalKey);
            command.Parameters.AddWithValue("input_ref", job.InputContextRef);
            command.Parameters.AddWithValue("context", NpgsqlDbType.Jsonb, job.TrustedContextJson);
            command.Parameters.AddWithValue("deadline", NpgsqlDbType.TimestampTz, job.DeadlineAt);
            command.Parameters.AddWithValue("trace_id", job.TraceId);
            command.Parameters.AddWithValue("dependencies", NpgsqlDbType.Jsonb, job.DependenciesJson);
            if (await command.ExecuteScalarAsync(cancellationToken) is not string id || id != job.JobId)
            {
                throw new InvalidDataException("Stored Agent Job identity differs from the prepared plan.");
            }

            committed.Add(id);
        }

        await transaction.CommitAsync(cancellationToken);
        return committed;
    }

    public async Task<LeasedAgentContext?> ReadLeasedContextAsync(AgentJobFence fence,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT job_id, job_type, input_context_ref, trusted_context::text, trace_id
            FROM agent_jobs.read_leased_context(@job, @attempt, @token)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var context = JsonSerializer.Deserialize<TrustedAgentJobContext>(reader.GetString(3),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
            ?? throw new InvalidDataException("Agent Job has no persisted authorization context.");
        return new(reader.GetString(0), reader.GetString(1), reader.GetString(2), context, reader.GetString(4));
    }

    public async Task<int> ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT agent_jobs.reconcile()");
        return (int)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidDataException("Agent Job reconciliation returned no outcome."));
    }
}
