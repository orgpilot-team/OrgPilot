using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackgroundWorker.Persistence;

internal sealed class ReplayJobStore(NpgsqlDataSource dataSource)
{
    public async Task<ReplayClaim?> ClaimAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            WITH next_job AS (
                SELECT j.run_id, j.stage
                FROM run_control.jobs j JOIN run_control.runs r ON r.id = j.run_id
                WHERE r.state = 'queued' AND r.due_at > clock_timestamp()
                    AND j.state = 'ready' AND j.available_at <= clock_timestamp()
                    AND j.attempt < @maximum
                    AND NOT EXISTS (
                        SELECT 1 FROM run_control.dependencies d JOIN run_control.jobs p
                            ON p.run_id = d.run_id AND p.stage = d.prerequisite
                        WHERE d.run_id = j.run_id AND d.stage = j.stage AND p.state <> 'succeeded')
                ORDER BY r.due_at, j.run_id, j.sequence
                LIMIT 1 FOR UPDATE OF j SKIP LOCKED
            ), claimed AS (
                UPDATE run_control.jobs j
                SET state = 'leased', attempt = j.attempt + 1, failure = NULL,
                    lease_until = least(r.due_at, clock_timestamp() + make_interval(secs => @lease))
                FROM next_job n JOIN run_control.runs r ON r.id = n.run_id
                WHERE j.run_id = n.run_id AND j.stage = n.stage
                RETURNING j.run_id, j.stage, j.attempt, r.plan, r.due_at, r.trace_parent
            ), audited AS (
                INSERT INTO run_control.attempts (run_id, stage, number, trace_id)
                SELECT run_id, stage, attempt, split_part(trace_parent, '-', 2) FROM claimed
            )
            SELECT c.plan::text, c.stage, c.attempt, c.due_at, c.trace_parent,
                coalesce((SELECT jsonb_object_agg(p.stage, p.result) FROM run_control.jobs p
                    WHERE p.run_id = c.run_id AND p.state = 'succeeded'), '{}'::jsonb)::text
            FROM claimed c
            """, connection);
        command.Parameters.AddWithValue("maximum", DurableJobPolicy.MaximumAttempts);
        command.Parameters.AddWithValue("lease", DurableJobPolicy.LeaseSeconds);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var run = JsonSerializer.Deserialize<ReplayRun>(reader.GetString(0))
            ?? throw new InvalidDataException("The stored replay plan is missing.");
        var results = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.GetString(5))
            ?? throw new InvalidDataException("The stored stage receipts are missing.");
        return new(run, reader.GetString(1), reader.GetInt32(2), reader.GetDateTime(3), results, reader.GetString(4));
    }

    public async Task<bool> RenewAsync(ReplayClaim claim, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE run_control.jobs j
            SET lease_until = least(r.due_at, clock_timestamp() + make_interval(secs => @lease))
            FROM run_control.runs r
            WHERE r.id = j.run_id AND j.run_id = @id AND j.stage = @stage AND j.attempt = @attempt
                AND j.state = 'leased' AND j.lease_until > clock_timestamp() AND r.due_at > clock_timestamp()
            """);
        AddClaim(command, claim);
        command.Parameters.AddWithValue("lease", DurableJobPolicy.LeaseSeconds);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<bool> FinishAsync(ReplayClaim claim, string? result, string? failure, bool transient,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            WITH finished AS (
                UPDATE run_control.jobs j
                SET state = CASE WHEN @result IS NOT NULL THEN 'succeeded'
                        WHEN @transient AND j.attempt < @maximum
                            AND clock_timestamp() + make_interval(secs => @retry) < r.due_at THEN 'ready'
                        ELSE 'failed' END,
                    lease_until = NULL, result = @result, failure = @failure,
                    available_at = clock_timestamp() + make_interval(secs => @retry),
                    finished_at = CASE WHEN @result IS NOT NULL OR NOT @transient OR j.attempt >= @maximum
                        OR clock_timestamp() + make_interval(secs => @retry) >= r.due_at
                        THEN clock_timestamp() END
                FROM run_control.runs r
                WHERE r.id = j.run_id AND j.run_id = @id AND j.stage = @stage AND j.attempt = @attempt
                    AND j.state = 'leased' AND j.lease_until > clock_timestamp() AND r.due_at > clock_timestamp()
                RETURNING j.run_id, j.stage, j.attempt
            )
            UPDATE run_control.attempts a SET ended_at = clock_timestamp(), outcome = coalesce(@failure, 'succeeded')
            FROM finished f WHERE a.run_id = f.run_id AND a.stage = f.stage AND a.number = f.attempt
            """);
        AddClaim(command, claim);
        command.Parameters.AddWithValue("result", NpgsqlDbType.Text, (object?)result ?? DBNull.Value);
        command.Parameters.AddWithValue("failure", NpgsqlDbType.Text, (object?)failure ?? DBNull.Value);
        command.Parameters.AddWithValue("transient", transient);
        command.Parameters.AddWithValue("maximum", DurableJobPolicy.MaximumAttempts);
        command.Parameters.AddWithValue("retry", DurableJobPolicy.RetrySeconds);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT pg_advisory_xact_lock(608536492);
            WITH expired AS (
                UPDATE run_control.jobs j
                SET state = CASE WHEN j.attempt < @maximum
                        AND j.lease_until + make_interval(secs => @retry) < r.due_at
                        AND clock_timestamp() < r.due_at THEN 'ready' ELSE 'failed' END,
                    available_at = j.lease_until + make_interval(secs => @retry),
                    lease_until = NULL,
                    failure = CASE WHEN r.due_at <= clock_timestamp() THEN 'deadline' ELSE 'lease-expired' END,
                    finished_at = CASE WHEN j.attempt >= @maximum OR r.due_at <= clock_timestamp()
                        OR j.lease_until + make_interval(secs => @retry) >= r.due_at THEN clock_timestamp() END
                FROM run_control.runs r
                WHERE r.id = j.run_id AND j.state = 'leased' AND j.lease_until <= clock_timestamp()
                RETURNING j.run_id, j.stage, j.attempt, j.failure
            )
            UPDATE run_control.attempts a SET ended_at = clock_timestamp(), outcome = e.failure
            FROM expired e WHERE a.run_id = e.run_id AND a.stage = e.stage AND a.number = e.attempt;

            WITH RECURSIVE blocked(run_id, stage) AS (
                SELECT d.run_id, d.stage FROM run_control.dependencies d JOIN run_control.jobs p
                    ON p.run_id = d.run_id AND p.stage = d.prerequisite
                WHERE p.state IN ('failed','blocked')
                UNION
                SELECT d.run_id, d.stage FROM run_control.dependencies d JOIN blocked b
                    ON b.run_id = d.run_id AND b.stage = d.prerequisite
            )
            UPDATE run_control.jobs j SET state = 'blocked', failure = 'prerequisite-failed',
                finished_at = clock_timestamp()
            FROM blocked b WHERE j.run_id = b.run_id AND j.stage = b.stage AND j.state = 'ready';

            UPDATE run_control.jobs j SET state = 'failed', failure = 'deadline', finished_at = clock_timestamp()
            FROM run_control.runs r WHERE r.id = j.run_id AND j.state = 'ready' AND r.due_at <= clock_timestamp();

            """, connection, transaction);
        command.Parameters.AddWithValue("maximum", DurableJobPolicy.MaximumAttempts);
        command.Parameters.AddWithValue("retry", DurableJobPolicy.RetrySeconds);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static void AddClaim(NpgsqlCommand command, ReplayClaim claim)
    {
        command.Parameters.AddWithValue("id", claim.Run.Id);
        command.Parameters.AddWithValue("stage", claim.Stage);
        command.Parameters.AddWithValue("attempt", claim.Attempt);
    }
}
