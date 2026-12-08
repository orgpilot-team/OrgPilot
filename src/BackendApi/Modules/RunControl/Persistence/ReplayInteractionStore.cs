using Npgsql;
using NpgsqlTypes;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed record ReplayInteractionReceipt(string State, string? JobId, string? FailureCode);

internal sealed class ReplayInteractionStore(NpgsqlDataSource source)
{
    internal async Task<ReplayInteractionReceipt?> ReadAsync(string run, string input, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT state,job_id,failure_code FROM run_control.interaction_receipts
            WHERE run_id=@run AND input_id=@input
            """);
        command.Parameters.AddWithValue("run", run);
        command.Parameters.AddWithValue("input", input);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token) ? new(reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)) : null;
    }

    internal async Task<ReplayInteractionReceipt> RecordAsync(string run, ScriptedInput input,
        ReplayInteractionReceipt receipt, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            INSERT INTO run_control.interaction_receipts AS prior(run_id,input_id,kind,state,job_id,failure_code)
            SELECT r.id,@input,@kind,@state,@job,@failure FROM run_control.runs r
            WHERE r.id=@run AND EXISTS (
                SELECT 1 FROM jsonb_array_elements(r.plan->'Inputs') item
                WHERE item->>'Id'=@input AND item->>'Kind'=@kind)
            ON CONFLICT(run_id,input_id) DO UPDATE SET state=excluded.state,
                job_id=coalesce(prior.job_id,excluded.job_id),failure_code=excluded.failure_code,
                updated_at=clock_timestamp()
            WHERE prior.state='queued' AND (prior.job_id IS NULL OR prior.job_id=excluded.job_id)
            """);
        command.Parameters.AddWithValue("run", run);
        command.Parameters.AddWithValue("input", input.Id);
        command.Parameters.AddWithValue("kind", input.Kind);
        command.Parameters.AddWithValue("state", receipt.State);
        command.Parameters.AddWithValue("job", NpgsqlDbType.Text, (object?)receipt.JobId ?? DBNull.Value);
        command.Parameters.AddWithValue("failure", NpgsqlDbType.Text, (object?)receipt.FailureCode ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(token);
        return await ReadAsync(run, input.Id, token) ?? throw new InvalidDataException("Replay interaction is not pinned.");
    }
}
