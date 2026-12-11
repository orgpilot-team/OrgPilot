using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record StoredDocumentCandidate(string PayloadJson, string ModelCompletion,
    string RequestHash, string Model, int OutputBound);

internal sealed record StoredDocumentStatus(string State, DocumentReceipt Receipt, DocumentAnalysisResult? Result,
    string? ValidationReceiptRef, string? FailureCode);

internal sealed class PostgreSqlDocumentStore(NpgsqlDataSource source)
{
    internal async Task RecordAsync(DocumentReceipt receipt, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT agent_jobs.record_document(@ref,@actor,@request,@run,@payload)
            """);
        command.Parameters.AddWithValue("ref", receipt.ReceiptRef);
        command.Parameters.AddWithValue("actor", receipt.ActorId);
        command.Parameters.AddWithValue("request", receipt.RequestKey);
        command.Parameters.AddWithValue("run", receipt.RunId ?? "");
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(receipt));
        if (await command.ExecuteScalarAsync(token) is not true)
        {
            throw new InvalidOperationException("The document request key was already used with different content.");
        }
    }

    internal async Task<DocumentReceipt?> ReadInputAsync(AgentJobFence fence, CancellationToken token)
    {
        await using var command = source.CreateCommand("SELECT agent_jobs.read_document_input(@job,@attempt,@token)");
        Bind(command, fence);
        return await command.ExecuteScalarAsync(token) is string payload
            ? JsonSerializer.Deserialize<DocumentReceipt>(payload) : null;
    }

    internal async Task<DateTimeOffset?> ReadProductAdmissionTimeAsync(AgentJobFence fence, CancellationToken token)
    {
        await using var command = source.CreateCommand(
            "SELECT agent_jobs.read_product_document_admitted_at(@job,@attempt,@token)");
        Bind(command, fence);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token) && !reader.IsDBNull(0)
            ? reader.GetFieldValue<DateTimeOffset>(0) : null;
    }

    internal async Task<StoredDocumentCandidate?> ReadCandidateAsync(AgentJobFence fence, string candidateRef,
        CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT * FROM agent_jobs.read_document_binding(@job,@attempt,@token,@candidate)
            """);
        Bind(command, fence);
        command.Parameters.AddWithValue("candidate", candidateRef);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4))
            : null;
    }

    internal async Task<AcceptedQuestion?> AcceptAsync(AgentJobFence fence, string candidateRef,
        DocumentAnalysisResult? result, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT * FROM agent_jobs.accept_document(@job,@attempt,@token,@candidate,@result)
            """);
        Bind(command, fence);
        command.Parameters.AddWithValue("candidate", candidateRef);
        command.Parameters.AddWithValue("result", NpgsqlDbType.Jsonb,
            result is null ? DBNull.Value : JsonSerializer.Serialize(result));
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token) ? new(reader.GetString(0), reader.GetString(1)) : null;
    }

    internal async Task<StoredDocumentStatus?> ReadStatusAsync(string jobId, string actor, string organization,
        string policy, string? runId, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT * FROM agent_jobs.read_document_status(@job,@actor,@organization,@policy,@run)
            """);
        command.Parameters.AddWithValue("job", jobId);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("organization", organization);
        command.Parameters.AddWithValue("policy", policy);
        command.Parameters.AddWithValue("run", NpgsqlDbType.Text, (object?)runId ?? DBNull.Value);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
        {
            return null;
        }

        return new(reader.GetString(0), JsonSerializer.Deserialize<DocumentReceipt>(reader.GetString(1))
            ?? throw new InvalidDataException("Missing document receipt."),
            reader.IsDBNull(2) ? null : JsonSerializer.Deserialize<DocumentAnalysisResult>(reader.GetString(2)),
            reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4));
    }

    private static void Bind(NpgsqlCommand command, AgentJobFence fence)
    {
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
    }
}
