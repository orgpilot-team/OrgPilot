using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.Acceptance;

// Uses only the actual Runtime login for execution and the API login for reconciliation.
// The migration owner advances the fixture's lease instead of sleeping.
internal static class AgentJobRuntimeChecks
{
    internal static async Task RunAsync(string runtimeConnection, NpgsqlDataSource admin, NpgsqlDataSource api,
        string analysisId, string analysisType, string writerId, string writerType)
    {
        await using var first = new NpgsqlConnection(runtimeConnection);
        await using var second = new NpgsqlConnection(runtimeConnection);
        await first.OpenAsync();
        await second.OpenAsync();
        foreach (var connection in new[] { first, second })
        {
            await using var role = new NpgsqlCommand("SET ROLE orgpilot_agent_runtime", connection);
            await role.ExecuteNonQueryAsync();
            await using var identity = new NpgsqlCommand("""
                SELECT session_user = 'orgpilot_agent_login' AND current_user = 'orgpilot_agent_runtime'
                """, connection);
            Check(await identity.ExecuteScalarAsync() is true, "Runtime uses its dedicated privilege role");
        }

        var concurrent = await Task.WhenAll(ClaimAsync(first, analysisType), ClaimAsync(second, analysisType));
        Check(concurrent.Count(claim => claim is not null) == 1, "Only one concurrent Runtime claim succeeds");
        var claim = concurrent.Single(value => value is not null)!;
        Check(claim.JobId == analysisId && claim.Attempt == 1, "Claim returns the expected sealed analysis job");

        var backend = new PostgreSqlAgentJobRepository(api);
        var fence = new AgentJobFence(claim.JobId, claim.Attempt, claim.Token);
        var leased = await backend.ReadLeasedContextAsync(fence, CancellationToken.None);
        Check(leased is not null && leased.Context.ActorId == "fixture-actor"
            && leased.Context.EvidenceRefs.SequenceEqual(["fixture-evidence"]),
            "Backend recovers only persisted actor and pinned evidence references");
        Check(await backend.ReadLeasedContextAsync(fence with { JobId = writerId }, CancellationToken.None) is null,
            "A fence cannot authorize another job");
        await using (var forbidden = Command(first, claim, """
            SELECT count(*) FROM agent_jobs.read_leased_context(@job,@attempt,@token)
            """))
        {
            var rejected = false;
            try
            {
                await forbidden.ExecuteScalarAsync();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                rejected = true;
            }

            Check(rejected, "Only Backend can recover authorization context for evidence delivery");
        }

        await using (var denied = new NpgsqlCommand("SELECT job_id FROM agent_jobs.jobs", first))
        {
            var rejected = false;
            try
            {
                await denied.ExecuteScalarAsync();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                rejected = true;
            }

            Check(rejected, "Runtime cannot read raw job tables");
        }

        Check(await ClaimAsync(second, writerType) is null, "Writer waits for the analysis dependency");
        var candidate = await ExecuteAsync(first, claim, """
            SELECT agent_jobs.save_candidate(@job, @attempt, @token, 1, 'generation', NULL,
                '{"value":12345678901234567890.123456789}'::jsonb)
            """) as string;
        Check(candidate is not null, "Runtime persists an untrusted candidate with the current fence");
        await using (var checkpoint = Command(first, claim, """
            SELECT agent_jobs.save_checkpoint(@job, @attempt, @token, 1, 'fixture-graph', '1',
                jsonb_build_object('phase', 'generated', 'candidate_ref', CAST(@candidate AS text)))
            """))
        {
            checkpoint.Parameters.AddWithValue("candidate", candidate!);
            Check(await checkpoint.ExecuteScalarAsync() is string, "Runtime persists a checkpoint");
        }

        var wrong = claim with { JobId = writerId };
        Check(await ExecuteAsync(first, wrong, """
            SELECT count(*) FROM agent_jobs.load_candidates(@job, @attempt, @token)
            """) is 0L, "Lease token does not reveal another job's artifacts");

        await using (var expire = admin.CreateCommand("""
            UPDATE agent_jobs.jobs SET lease_until = clock_timestamp() - interval '3 seconds' WHERE job_id = @job
            """))
        {
            expire.Parameters.AddWithValue("job", analysisId);
            Check(await expire.ExecuteNonQueryAsync() == 1, "Fixture lease expired");
        }

        await using (var reconcile = api.CreateCommand("SELECT agent_jobs.reconcile()"))
        {
            await reconcile.ExecuteScalarAsync();
        }

        var recovered = await ClaimAsync(second, analysisType);
        Check(recovered is not null && recovered.JobId == analysisId && recovered.Attempt == 2
            && recovered.Token != claim.Token, "Recovered attempt has a new fence");
        Check(await backend.ReadLeasedContextAsync(fence, CancellationToken.None) is null,
            "Backend rejects a replaced attempt before evidence delivery");
        Check(await backend.ReadLeasedContextAsync(new AgentJobFence(analysisId, recovered!.Attempt, recovered.Token),
            CancellationToken.None) is not null, "Recovered lease can reauthorize its original context");
        Check(await ExecuteAsync(first, claim, """
            SELECT count(*) FROM agent_jobs.load_checkpoint(@job, @attempt, @token)
            """) is 0L, "Expired attempt cannot read checkpoint");
        Check(await ExecuteAsync(second, recovered!, """
            SELECT count(*) FROM agent_jobs.load_candidates(@job, @attempt, @token)
            WHERE attempt_number = 1 AND payload->>'value' = '12345678901234567890.123456789'
            """) is 1L, "Recovered candidate preserves its exact numeric payload");
        Check(await ExecuteAsync(second, recovered!, """
            SELECT count(*) FROM agent_jobs.load_checkpoint(@job, @attempt, @token)
            WHERE attempt_number = 1 AND sequence = 1
            """) is 1L, "Recovered Runtime loads the prior committed checkpoint");
        Check(await ExecuteAsync(second, recovered!, """
            SELECT agent_jobs.fail(@job, @attempt, @token, 'fixture-failure', false)
            """) is true, "Recovered attempt settles explicit failure");
        var writer = await ClaimAsync(first, writerType);
        Check(writer is not null && writer.JobId == writerId, "Writer completion dependency is released on failure");
        Check(await ExecuteAsync(first, writer!, """
            SELECT agent_jobs.fail(@job, @attempt, @token, 'fixture-failure', false)
            """) is true, "Writer fixture settles without accepting unvalidated content");
    }

    private static async Task<RuntimeClaim?> ClaimAsync(NpgsqlConnection connection, string jobType)
    {
        await using var command = new NpgsqlCommand("""
            SELECT job_id, attempt_number, lease_token FROM agent_jobs.claim(@types)
            """, connection);
        command.Parameters.AddWithValue("types", NpgsqlDbType.Array | NpgsqlDbType.Text, new[] { jobType });
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync()
            ? new(reader.GetString(0), reader.GetInt32(1), reader.GetGuid(2))
            : null;
    }

    private static async Task<object?> ExecuteAsync(NpgsqlConnection connection, RuntimeClaim claim, string sql)
    {
        await using var command = Command(connection, claim, sql);
        return await command.ExecuteScalarAsync();
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, RuntimeClaim claim, string sql)
    {
        var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("job", claim.JobId);
        command.Parameters.AddWithValue("attempt", claim.Attempt);
        command.Parameters.AddWithValue("token", claim.Token);
        return command;
    }

    private static void Check(bool success, string name)
    {
        if (!success)
        {
            throw new InvalidDataException("Agent Runtime check failed: " + name);
        }

        Console.WriteLine("PASS " + name);
    }

    private sealed record RuntimeClaim(string JobId, int Attempt, Guid Token);
}
