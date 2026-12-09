using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record SupplementaryEvidenceReservation(string Status, string? RequestId);

internal sealed record CompletedSupplementaryRequest(int Ordinal, string RequestId, string? RequestJson,
    string ResultJson, string ProvenanceJson);

internal sealed record SealedAnalysisInput(string ContextRef, string InputJson, string ContextHash,
    string? ModelInputJson = null);

internal sealed record StoredEvidenceSelection(string RequestHash, string Model, int OutputBound, string Completion);

internal sealed class PostgreSqlSupplementaryEvidenceStore(NpgsqlDataSource dataSource)
{
    internal async Task<SupplementaryEvidenceReservation> ReserveAsync(AgentJobFence fence, string reportId,
        AuthorizedAnalysisInput context, int ordinal, string requestJson, int maximumRequests,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.reserve_supplementary_request(@job,@attempt,@token,@report,
                @context_hash,@authorization,@ordinal,@request,@maximum)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("report", reportId);
        command.Parameters.AddWithValue("context_hash", context.Input.ContextHash);
        command.Parameters.AddWithValue("authorization", context.AuthorizationReceipt);
        command.Parameters.AddWithValue("ordinal", ordinal);
        command.Parameters.AddWithValue("request", requestJson);
        command.Parameters.AddWithValue("maximum", maximumRequests);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidDataException("Supplementary evidence admission returned no status.");
        }

        return new(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
    }

    internal async Task<string?> CompleteAsync(AgentJobFence fence, string reportId, AuthorizedAnalysisInput context,
        int ordinal, string requestId, PreparedSupplementaryResult result, CancellationToken cancellationToken)
    {
        if (!ReportMessageSchema.IsValid("SupplementaryEvidenceResult", result.ResultJson))
        {
            return null;
        }

        await using var command = dataSource.CreateCommand("""
            SELECT report_analysis.complete_supplementary_request(@job,@attempt,@token,@report,
                @context_hash,@authorization,@ordinal,@request_id,@result,@provenance,@read)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("report", reportId);
        command.Parameters.AddWithValue("context_hash", context.Input.ContextHash);
        command.Parameters.AddWithValue("authorization", context.AuthorizationReceipt);
        command.Parameters.AddWithValue("ordinal", ordinal);
        command.Parameters.AddWithValue("request_id", requestId);
        command.Parameters.AddWithValue("result", NpgsqlDbType.Jsonb, result.ResultJson);
        command.Parameters.AddWithValue("provenance", NpgsqlDbType.Jsonb, result.ProvenanceJson);
        command.Parameters.AddWithValue("read", NpgsqlDbType.Uuid, (object?)result.ReadReceipt ?? DBNull.Value);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    internal async Task<StoredEvidenceSelection?> ReadSelectionAsync(AgentJobFence fence, int ordinal,
        Guid callId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.read_evidence_selection_call(@job,@attempt,@token,@ordinal,@call)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("ordinal", ordinal);
        command.Parameters.AddWithValue("call", callId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetString(3)) : null;
    }

    internal async Task<SealedAnalysisInput?> SealAsync(AgentJobFence fence, string reportId,
        AuthorizedAnalysisInput context, CumulativeAnalysisInput input, IReadOnlyDictionary<string, Guid?> proofs,
        CancellationToken cancellationToken)
    {
        if (!ReportMessageSchema.IsValid("AnalysisInput", input.InputJson))
        {
            return null;
        }

        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.seal_cumulative_input(@job,@attempt,@token,@report,
                @base_hash,@authorization,@input,@provenance,@proofs)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("report", reportId);
        command.Parameters.AddWithValue("base_hash", context.Input.ContextHash);
        command.Parameters.AddWithValue("authorization", context.AuthorizationReceipt);
        command.Parameters.AddWithValue("input", NpgsqlDbType.Jsonb, input.InputJson);
        command.Parameters.AddWithValue("provenance", NpgsqlDbType.Jsonb, input.ProvenanceJson);
        command.Parameters.AddWithValue("proofs", NpgsqlDbType.Jsonb, System.Text.Json.JsonSerializer.Serialize(proofs));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetString(0), reader.GetString(1), reader.GetString(2)) : null;
    }

    internal async Task<IReadOnlyList<CompletedSupplementaryRequest>> ReadCompletedAsync(AgentJobFence fence,
        string reportId, AuthorizedAnalysisInput context, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.read_completed_supplementary(@job,@attempt,@token,@report,
                @context_hash,@authorization)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("report", reportId);
        command.Parameters.AddWithValue("context_hash", context.Input.ContextHash);
        command.Parameters.AddWithValue("authorization", context.AuthorizationReceipt);
        var results = new List<CompletedSupplementaryRequest>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new(reader.GetInt32(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3), reader.GetString(4)));
        }

        return results;
    }
}
