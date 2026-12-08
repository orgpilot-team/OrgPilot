using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record StoredQuestionCandidate(string PayloadJson, string? ModelCompletion);

internal sealed record AcceptedQuestion(string ResultRef, string ValidationReceiptRef);

internal sealed record StoredQuestionStatus(TrustedAgentJobContext Context, string State,
    string? ResultRef, string? ValidationReceiptRef, string? FailureCode, string? PayloadJson, string TraceId,
    string? ChartBundleJson = null);

internal sealed class PostgreSqlQuestionStore(NpgsqlDataSource source)
{
    internal async Task<StoredQuestionCandidate?> ReadCandidateAsync(AgentJobFence fence, string candidateRef,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT payload_json,model_completion FROM agent_jobs.read_question_candidate(@job,@attempt,@token,@candidate)
            """);
        Bind(command, fence, candidateRef);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetString(0), Optional(reader, 1)) : null;
    }

    internal async Task<AcceptedQuestion?> ReadAcceptedAsync(AgentJobFence fence, string candidateRef,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT result_ref,receipt_ref FROM agent_jobs.read_accepted_question(@job,@attempt,@token,@candidate)
            """);
        Bind(command, fence, candidateRef);
        return await ReadAcceptanceAsync(command, cancellationToken);
    }

    internal async Task<AcceptedQuestion?> AcceptAsync(AgentJobFence fence, string candidateRef,
        Guid? queryId, string answerJson, CancellationToken cancellationToken, ChartBundle? chartBundle = null)
    {
        await using var command = source.CreateCommand("""
            SELECT result_ref,receipt_ref FROM agent_jobs.accept_question(@job,@attempt,@token,@candidate,@query,@answer,@chart_json,@chart_hash)
            """);
        Bind(command, fence, candidateRef);
        command.Parameters.AddWithValue("query", NpgsqlDbType.Uuid, (object?)queryId ?? DBNull.Value);
        command.Parameters.AddWithValue("answer", NpgsqlDbType.Jsonb, answerJson);
        var bytes = chartBundle is null ? null : ChartSpecSerializer.SerializeBundle(chartBundle);
        command.Parameters.AddWithValue("chart_json", NpgsqlDbType.Text,
            bytes is null ? DBNull.Value : (object)Encoding.UTF8.GetString(bytes));
        command.Parameters.AddWithValue("chart_hash", NpgsqlDbType.Text,
            bytes is null ? DBNull.Value : (object)Convert.ToHexStringLower(SHA256.HashData(bytes)));
        return await ReadAcceptanceAsync(command, cancellationToken);
    }

    internal async Task<StoredQuestionStatus?> ReadStatusAsync(string jobId, string actorId,
        string organizationVersion, string policyVersion, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT trusted_context::text,state,result_ref,receipt_ref,failure_code,payload_json,trace_id,chart_bundle_json
            FROM agent_jobs.read_question_status_with_chart(@job,@actor,@organization,@policy)
            """);
        command.Parameters.AddWithValue("job", jobId);
        command.Parameters.AddWithValue("actor", actorId);
        command.Parameters.AddWithValue("organization", organizationVersion);
        command.Parameters.AddWithValue("policy", policyVersion);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var context = JsonSerializer.Deserialize<TrustedAgentJobContext>(reader.GetString(0),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })
            ?? throw new InvalidDataException("A saved question is missing its trusted context.");
        return new(context, reader.GetString(1), Optional(reader, 2), Optional(reader, 3),
            Optional(reader, 4), Optional(reader, 5), reader.GetString(6), Optional(reader, 7));
    }

    private static async Task<AcceptedQuestion?> ReadAcceptanceAsync(NpgsqlCommand command,
        CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new(reader.GetString(0), reader.GetString(1)) : null;
    }

    private static void Bind(NpgsqlCommand command, AgentJobFence fence, string candidateRef)
    {
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("candidate", candidateRef);
    }

    private static string? Optional(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
