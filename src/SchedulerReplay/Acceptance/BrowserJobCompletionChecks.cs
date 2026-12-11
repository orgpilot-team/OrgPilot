using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.Foundation.Archive;

namespace OrgPilot.Acceptance;

// Test executable only. The real runtime lease, candidate, model-call and
// acceptance boundaries are used. No provider, result-row injection or
// production API endpoint is introduced.
internal static class BrowserJobCompletionChecks
{
    internal static async Task RunAsync(string kind, string jobId, string apiConnection,
        string runtimeConnection, string fixtureConnection, string archiveRoot, string dataDirectory, string outputDirectory)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted" ||
            kind is not ("question" or "document") || !jobId.StartsWith("agent-", StringComparison.Ordinal))
            throw new InvalidOperationException("Only a disposable GitHub-hosted browser fixture is allowed.");
        foreach (var (value, role) in new[] { (apiConnection, "orgpilot_api"),
            (runtimeConnection, "orgpilot_agent_login"), (fixtureConnection, "orgpilot_admin") })
        {
            var connectionSettings = new NpgsqlConnectionStringBuilder(value);
            if (connectionSettings.Host != "127.0.0.1" || connectionSettings.Database != "orgpilot" || connectionSettings.Username != role)
                throw new InvalidOperationException("Unexpected disposable fixture connection.");
        }

        await using var api = NpgsqlDataSource.Create(apiConnection);
        await using var runtime = new NpgsqlConnection(runtimeConnection);
        await using var fixture = NpgsqlDataSource.Create(fixtureConnection);
        var type = kind == "question" ? "AnswerManagerQuestion" : "AnalyzeDocument";
        await using (var guard = fixture.CreateCommand("""
            SELECT EXISTS (SELECT 1 FROM run_control.runs WHERE id='workflow-browser-acceptance-latest'
                AND replay_id='workflow-browser-acceptance')
                AND (SELECT count(*) FROM agent_jobs.jobs WHERE job_type=@type AND state='ready')=1
                AND EXISTS (SELECT 1 FROM agent_jobs.jobs WHERE job_id=@job AND job_type=@type
                    AND state='ready' AND run_id IS NULL AND trusted_context->>'actor_id'='M01')
            """))
        {
            guard.Parameters.AddWithValue("type", type);
            guard.Parameters.AddWithValue("job", jobId);
            if (await guard.ExecuteScalarAsync() is not true)
                throw new InvalidOperationException("Expected isolated browser job was not found.");
        }

        Console.WriteLine("PASS Browser fixture guard");
        await runtime.OpenAsync();
        await using (var role = new NpgsqlCommand("SET ROLE orgpilot_agent_runtime", runtime))
        {
            await role.ExecuteNonQueryAsync();
        }

        await using (var identity = new NpgsqlCommand("""
            SELECT session_user = 'orgpilot_agent_login' AND current_user = 'orgpilot_agent_runtime'
            """, runtime))
        {
            if (await identity.ExecuteScalarAsync() is not true)
            {
                throw new InvalidOperationException("Browser fixture did not assume the restricted Runtime role.");
            }
        }

        Console.WriteLine("PASS Browser fixture uses its dedicated Runtime privilege role");
        AgentJobFence fence;
        await using (var claim = RuntimeCommand(
            "SELECT job_id,attempt_number,lease_token FROM agent_jobs.claim(ARRAY[@type])"))
        {
            claim.Parameters.AddWithValue("type", type);
            await using var reader = await claim.ExecuteReaderAsync();
            if (!await reader.ReadAsync() || reader.GetString(0) != jobId)
                throw new InvalidOperationException("Unexpected job claimed by the fixture.");
            fence = new(reader.GetString(0), reader.GetInt32(1), reader.GetGuid(2));
        }

        Console.WriteLine("PASS Browser fixture claimed the exact job");
        var settings = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(options, apiConnection);
        await using var configuration = new ConfigurationDbContext(options.Options);
        var versions = new ConfigurationVersionReader(configuration);
        var archive = new FileSystemArchive(archiveRoot);
        var repository = new PostgreSqlAgentJobRepository(api);
        var gateway = new AgentRuntimeGateway(repository, NullLogger<AgentRuntimeGateway>.Instance);
        var query = new PostgreSqlScopedQuery(api);
        var identities = new ManagerIdentityResolver([]);
        var policy = new AccessPolicy();
        var audit = new AuditService(new PostgreSqlAuditStore(api));
        var evidence = new ReportEvidenceService(identities, policy, query, audit);
        var documents = new DocumentProcessingRunner(archive, new ArchivedDocumentParser(archive),
            new PostgreSqlDocumentStore(api), gateway, repository, query, evidence, policy, versions, settings, TimeProvider.System);

        if (kind == "question")
        {
            var schemas = new SubmissionSchemas(dataDirectory);
            var questions = new InteractiveQuestionService(gateway, repository, new PostgreSqlQuestionStore(api),
                query, policy, versions, settings, TimeProvider.System,
                new ScopedEvidenceService(identities, policy, query, audit),
                new AdHocEvidenceService(identities, policy, query, audit), schemas,
                new SubmissionExporter(schemas, new SubmissionDirectory(outputDirectory),
                    new PostgreSqlSubmissionReceiptStore(api)), documents);
            if (await questions.InputAsync(fence, default) is not { Mode: "registered", Measure: "K_ORG_ORDERS", ScopeId: "ORG" })
                throw new InvalidDataException("Browser question lacks the expected authorized registered input.");
            Console.WriteLine("PASS Browser fixture registered question input");
            var candidate = await SaveCandidateAsync("""{"kind":"registered"}""");
            if (await questions.AcceptAsync(fence, candidate, default) is null)
                throw new InvalidDataException("The Backend rejected the registered browser question.");
        }
        else
        {
            var input = await documents.InputAsync(fence, default)
                ?? throw new InvalidDataException("Missing authorized browser document input.");
            Console.WriteLine("PASS Browser fixture authorized document input");
            using var source = JsonDocument.Parse(input);
            var metric = source.RootElement.GetProperty("metrics").EnumerateArray().Single(m =>
                m.GetProperty("kpi_id").GetString() == "K_ORG_ONTIME" &&
                m.GetProperty("scope_id").GetString() == "ORG").GetProperty("reference").GetString();
            var revised = source.RootElement.GetProperty("revision_feedback").ValueKind != JsonValueKind.Null;
            var ordinal = revised ? 2 : 1;
            if (!source.RootElement.GetProperty("fragments").EnumerateArray().Any(f => f.GetProperty("ordinal").GetInt32() == ordinal))
                throw new InvalidDataException("Expected verified document fragment is absent.");
            var completion = JsonSerializer.Serialize(new
            {
                kind = "proposal", fragment_ordinals = new[] { ordinal },
                action = revised ? "review-quality" : "verify-discrepancy",
                target_ref = metric, guardrail_ref = metric, measurement_days = 3, deadline_days = 2
            });
            var request = JsonSerializer.Serialize(new
            {
                model = "fixture-model", temperature = 0, max_tokens = 512, stream = false,
                messages = new[] { new { role = "system", content = ReportModelRequestBinding.LoadPrompt("document-selection-v1.txt") },
                    new { role = "user", content = input } }
            });
            Guid call;
            await using (var reserve = RuntimeCommand("""
                SELECT (agent_jobs.reserve_model_call(@job,@attempt,@token,'document-selection-v1',@hash,
                    'fixture','fixture-model',16384,512,0,0)->>'call_id')::uuid
                """))
            {
                Bind(reserve);
                reserve.Parameters.AddWithValue("hash", ReportModelRequestBinding.Hash(request));
                call = (Guid)(await reserve.ExecuteScalarAsync() ?? throw new InvalidDataException("Fixture call not reserved."));
            }
            await using (var settle = RuntimeCommand("""
                SELECT agent_jobs.settle_model_call(@job,@attempt,@token,@call,'succeeded',25,10,10,@completion,NULL,false)
                """))
            {
                Bind(settle);
                settle.Parameters.AddWithValue("call", call);
                settle.Parameters.AddWithValue("completion", completion);
                if (await settle.ExecuteScalarAsync() is not true)
                    throw new InvalidDataException("Fixture model call could not be settled.");
            }

            Console.WriteLine("PASS Browser fixture settled simulated model call");
            var candidate = await SaveCandidateAsync(JsonSerializer.Serialize(new
            {
                model_call_id = call, selection = JsonSerializer.Deserialize<JsonElement>(completion)
            }));
            if (await documents.AcceptAsync(fence, candidate, request, default) is null)
                throw new InvalidDataException("The Backend rejected the browser document candidate.");
        }

        Console.WriteLine("PASS Actual browser job accepted through the fenced Backend validator (no paid provider).");

        async Task<string> SaveCandidateAsync(string payload)
        {
            await using var command = RuntimeCommand(
                "SELECT agent_jobs.save_candidate(@job,@attempt,@token,1,'generation',NULL,@payload)");
            Bind(command);
            command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, payload);
            return (string)(await command.ExecuteScalarAsync() ?? throw new InvalidDataException("Missing browser candidate."));
        }

        NpgsqlCommand RuntimeCommand(string sql) => new(sql, runtime);

        void Bind(NpgsqlCommand command)
        {
            command.Parameters.AddWithValue("job", fence.JobId);
            command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
            command.Parameters.AddWithValue("token", fence.LeaseToken);
        }
    }
}
