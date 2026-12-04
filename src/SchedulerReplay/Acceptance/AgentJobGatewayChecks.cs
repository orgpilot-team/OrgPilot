using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.Acceptance;

// Deliberately commits plans using the real Backend role. Only run on a disposable migrated database.
internal static class AgentJobGatewayChecks
{
    internal static async Task RunAsync(string apiConnection, string migrationConnection,
        string runtimeConnection)
    {
        await using var admin = NpgsqlDataSource.Create(migrationConnection);
        await using var api = NpgsqlDataSource.Create(apiConnection);
        await using (var identity = api.CreateCommand("SELECT current_user"))
        {
            Check(await identity.ExecuteScalarAsync() is "orgpilot_api", "Use the actual Backend login");
        }

        await using (var empty = admin.CreateCommand("SELECT count(*) FROM agent_jobs.jobs"))
        {
            Check(await empty.ExecuteScalarAsync() is 0L, "Dedicated database has no Agent Jobs");
        }

        var gateway = new AgentRuntimeGateway(new PostgreSqlAgentJobRepository(api),
            NullLogger<AgentRuntimeGateway>.Instance);
        var prefix = Guid.NewGuid().ToString("N");
        var context = new TrustedAgentJobContext("fixture-actor", "report-package", "monitor-performance",
            "fixture-scope", "fixture-fingerprint", "fixture-snapshot", "fixture-organization", "fixture-policy",
            "fixture-configuration", "1.0", "fixture-prompt", ["fixture-evidence"]);
        var deadline = DateTimeOffset.UtcNow.AddMinutes(2);
        // Fixture types are never routed to a real graph.
        var analysis = new AgentJobRequest("fixture-analysis-" + prefix, "fixture-occurrence", null,
            "fixture-analysis-context", context, deadline, []);
        var analysisId = AgentRuntimeGateway.GetJobId(analysis);
        var writer = new AgentJobRequest("fixture-writer-" + prefix, "fixture-manager-report", null,
            "fixture-writer-context", context, deadline,
            [new AgentJobDependency(analysisId, AgentDependencyKind.RequiresCompletion)]);
        var writerId = AgentRuntimeGateway.GetJobId(writer);
        var first = await gateway.CommitAsync([analysis, writer], CancellationToken.None);
        Check(first.SequenceEqual([analysisId, writerId]), "Complete ordered plan committed before returning IDs");

        var duplicate = await Task.WhenAll(
            gateway.CommitAsync([analysis, writer], CancellationToken.None),
            gateway.CommitAsync([analysis, writer], CancellationToken.None));
        Check(duplicate.All(ids => ids.SequenceEqual(first)), "Concurrent duplicate plans return the same job IDs");

        var invalid = writer with
        {
            WorkloadRef = "fixture-invalid-writer",
            Dependencies = [new AgentJobDependency("missing-" + prefix, AgentDependencyKind.RequiresSuccess)]
        };
        var other = analysis with { WorkloadRef = "fixture-uncommitted-occurrence" };
        var rejected = false;
        try
        {
            await gateway.CommitAsync([other, invalid], CancellationToken.None);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InvalidParameterValue)
        {
            rejected = true;
        }

        Check(rejected, "Missing prerequisite rejects the complete batch");
        await using (var verify = admin.CreateCommand("""
            SELECT count(*) = 2 AND count(*) FILTER (WHERE plan_sealed_at IS NOT NULL) = 2
            FROM agent_jobs.jobs
            """))
        {
            Check(await verify.ExecuteScalarAsync() is true, "Rejected batch left no partial jobs");
        }

        await using (var verify = admin.CreateCommand("""
            SELECT count(*) = 1 FROM agent_jobs.dependencies
            WHERE job_id = @writer AND prerequisite_job_id = @analysis AND kind = 'requires_completion'
            """))
        {
            verify.Parameters.AddWithValue("writer", writerId);
            verify.Parameters.AddWithValue("analysis", analysisId);
            Check(await verify.ExecuteScalarAsync() is true, "Writer dependency was sealed with the plan");
        }

        // Verify the real login cannot inspect or mutate tables despite having the enqueue operation.
        await using (var forbidden = api.CreateCommand("SELECT job_id FROM agent_jobs.jobs LIMIT 1"))
        {
            rejected = false;
            try
            {
                await forbidden.ExecuteScalarAsync();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                rejected = true;
            }

            Check(rejected, "Backend role cannot bypass the scoped job operations with raw table reads");
        }

        await AgentJobRuntimeChecks.RunAsync(runtimeConnection, admin, api,
            analysisId, analysis.JobType, writerId, writer.JobType);

        // This is test-only cleanup using the migration owner, not a production cancellation operation.
        await using var db = await admin.OpenConnectionAsync();
        await using var transaction = await db.BeginTransactionAsync();
        await using var cleanup = new NpgsqlCommand("""
            DELETE FROM agent_jobs.checkpoints WHERE job_id = ANY(@ids);
            DELETE FROM agent_jobs.candidates WHERE job_id = ANY(@ids);
            DELETE FROM agent_jobs.dependencies WHERE job_id = ANY(@ids);
            DELETE FROM agent_jobs.attempts WHERE job_id = ANY(@ids);
            DELETE FROM agent_jobs.jobs WHERE job_id = ANY(@ids)
            """, db, transaction);
        cleanup.Parameters.AddWithValue("ids", NpgsqlDbType.Array | NpgsqlDbType.Text,
            new[] { analysisId, writerId });
        await cleanup.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
        Console.WriteLine("PASS Agent Job Gateway and restricted Runtime integration");
    }

    private static void Check(bool success, string name)
    {
        if (!success)
        {
            throw new InvalidDataException("Agent Job Gateway check failed: " + name);
        }

        Console.WriteLine("PASS " + name);
    }
}
