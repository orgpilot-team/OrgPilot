using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed class ReplayRunStore(ConfigurationDbContext db, ReplayDayBudget? budget = null) : IReplayRunStore
{
    public async Task<ReplayStatus> ExecuteStartAsync(string replayId, Func<CancellationToken, Task<ReplayStatus>> start,
        CancellationToken cancellationToken)
    {
        // Configuration writes use the same scoped context, so the plan and its commands commit together.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await using var command = Create("SELECT pg_advisory_xact_lock(hashtextextended(@replay, 0))", replayId);
        await command.ExecuteNonQueryAsync(cancellationToken);
        var result = await start(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<ReplayStatus?> ReadAsync(string replayId, int day, CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await CloseTerminalRunsAsync(replayId, cancellationToken);
            await using var command = Create("""
                SELECT r.plan::text, r.state, j.stage, j.state, j.result, j.failure, j.attempt
                FROM run_control.runs r JOIN run_control.jobs j ON j.run_id = r.id
                WHERE r.replay_id = @replay AND r.drop_day = @day ORDER BY j.sequence
                """, replayId);
            command.Parameters.AddWithValue("day", day);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            var plan = JsonSerializer.Deserialize<ReplayRun>(reader.GetString(0))
                ?? throw new InvalidDataException("The stored replay plan is missing.");
            var state = reader.GetString(1);
            var stages = new List<ReplayStageStatus>();
            do
            {
                stages.Add(new(reader.GetString(2), reader.GetString(3), ReadNullable(reader, 4),
                    ReadNullable(reader, 5), reader.GetInt32(6)));
            }
            while (await reader.ReadAsync(cancellationToken));

            return new(plan.Id, day, plan.Cutoff, state, stages, plan.Inputs);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public async Task<(string[] BatchIds, string? AnalyticsId)> ReadHistoryAsync(string replayId, int day,
        CancellationToken cancellationToken)
    {
        await CloseTerminalRunsAsync(replayId, cancellationToken);
        await using var command = Create("""
            SELECT r.drop_day, intake.result, evidence.result
            FROM run_control.runs r
            JOIN run_control.jobs intake ON intake.run_id = r.id AND intake.stage = @intake
            JOIN run_control.jobs evidence ON evidence.run_id = r.id AND evidence.stage = @evidence
            WHERE r.replay_id = @replay AND r.drop_day < @day AND r.state = 'succeeded'
                AND (NOT COALESCE((r.plan->>'RequiresManagerInteractions')::boolean,false)
                     OR NOT EXISTS (
                         SELECT 1 FROM jsonb_array_elements(r.plan->'Inputs') input
                         WHERE input->>'Kind' IN ('question','upload','decision')
                           AND NOT EXISTS (
                               SELECT 1 FROM run_control.interaction_receipts receipt
                               WHERE receipt.run_id = r.id AND receipt.input_id = input->>'Id'
                                 AND receipt.kind = input->>'Kind'
                                 AND (receipt.state IN ('applied','exported')
                                      OR (receipt.kind = 'question' AND receipt.state = 'artifact_failed')))))
            ORDER BY r.drop_day
            """, replayId);
        command.Parameters.AddWithValue("day", day);
        command.Parameters.AddWithValue("intake", ReplayStages.Intake);
        command.Parameters.AddWithValue("evidence", ReplayStages.ReportEvidence);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var batchIds = new List<string>();
        string? analyticsId = null;
        while (await reader.ReadAsync(cancellationToken))
        {
            if (reader.GetInt32(0) != batchIds.Count)
            {
                break;
            }

            batchIds.Add(reader.GetString(1));
            analyticsId = reader.GetString(2);
        }

        if (batchIds.Count != day)
        {
            throw new ReplayPredecessorException();
        }

        return (batchIds.ToArray(), analyticsId);
    }

    public async Task InsertAsync(ReplayRun run, CancellationToken cancellationToken)
    {
        await using var command = Create("""
            INSERT INTO run_control.runs (id, replay_id, drop_day, plan, due_at, trace_parent)
            VALUES (@id, @replay, @day, @plan, transaction_timestamp() + make_interval(secs => @budget), @trace);
            INSERT INTO run_control.jobs (run_id, stage, sequence) VALUES
                (@id, @intake, 0), (@id, @snapshot, 1), (@id, @kpis, 2), (@id, @evidence, 3);
            INSERT INTO run_control.dependencies (run_id, stage, prerequisite) VALUES
                (@id, @snapshot, @intake), (@id, @kpis, @snapshot),
                (@id, @evidence, @kpis);
            """, run.ReplayId);
        command.Parameters.AddWithValue("id", run.Id);
        command.Parameters.AddWithValue("day", run.DropDay);
        command.Parameters.AddWithValue("plan", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(run));
        command.Parameters.AddWithValue("budget", budget?.Seconds ?? DurableJobPolicy.DaySeconds);
        command.Parameters.AddWithValue("trace", Activity.Current?.Id ?? "");
        command.Parameters.AddWithValue("intake", ReplayStages.Intake);
        command.Parameters.AddWithValue("snapshot", ReplayStages.Snapshot);
        command.Parameters.AddWithValue("kpis", ReplayStages.Kpis);
        command.Parameters.AddWithValue("evidence", ReplayStages.ReportEvidence);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task CloseTerminalRunsAsync(string replayId, CancellationToken cancellationToken)
    {
        await using var command = Create("""
            UPDATE run_control.runs r SET state = CASE WHEN EXISTS (
                SELECT 1 FROM run_control.jobs f WHERE f.run_id = r.id AND f.state IN ('failed','blocked')
            ) THEN 'incomplete' ELSE 'succeeded' END
            WHERE r.replay_id = @replay AND r.state = 'queued' AND NOT EXISTS (
                SELECT 1 FROM run_control.jobs p WHERE p.run_id = r.id AND p.state IN ('ready','leased'))
            """, replayId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private NpgsqlCommand Create(string sql, string replayId)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction?)db.Database.CurrentTransaction?.GetDbTransaction();
        var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("replay", replayId);
        return command;
    }

    private static string? ReadNullable(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
