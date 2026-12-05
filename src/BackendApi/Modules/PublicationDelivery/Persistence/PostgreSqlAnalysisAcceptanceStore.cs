using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record AnalysisCorrectionPlan(string ReceiptRef, int Revision, string PredecessorRef, string Prompt);

internal sealed record AcceptedAnalysis(string BlockRef, string ValidationReceiptRef);

internal sealed record AnalysisAcceptanceRequest(string ReportId, string CandidateRef, Guid GenerationCall,
    string GenerationRequest, string? ReviewRef, Guid? ReviewCall, string? ReviewRequest)
{
    internal bool HasReview => ReviewRef is not null && ReviewCall is not null && ReviewRequest is not null;
    internal bool HasNoReview => ReviewRef is null && ReviewCall is null && ReviewRequest is null;
}

internal sealed class PostgreSqlAnalysisAcceptanceStore(NpgsqlDataSource dataSource)
{
    internal async Task<AcceptedAnalysis?> ReadAcceptedAsync(AgentJobFence fence, AnalysisAcceptanceRequest request,
        CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.read_accepted_analysis(@job,@attempt,@token,@report,@candidate,
                @generation_call,@generation_hash,@review,@review_call,@review_hash)
            """);
        Bind(command, fence, request);
        return await ReadResultAsync(command, cancellationToken);
    }

    internal async Task<AcceptedAnalysis?> AcceptAsync(AgentJobFence fence, AnalysisAcceptanceRequest request,
        AuthorizedAnalysisInput input, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.accept_initial_analysis(@job,@attempt,@token,@report,@candidate,
                @generation_call,@generation_hash,@review,@review_call,@review_hash,@context_hash,@authorization)
            """);
        Bind(command, fence, request);
        command.Parameters.AddWithValue("context_hash", input.Input.ContextHash);
        command.Parameters.AddWithValue("authorization", input.AuthorizationReceipt);
        return await ReadResultAsync(command, cancellationToken);
    }

    internal async Task<AnalysisCorrectionPlan?> PrepareCorrectionAsync(AgentJobFence fence,
        AnalysisAcceptanceRequest request, AuthorizedAnalysisInput input, AnalysisValidationResult validation,
        string prompt, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.prepare_analysis_correction(@job,@attempt,@token,@report,@candidate,
                @generation_call,@generation_hash,@review,@review_call,@review_hash,@context_hash,@authorization,
                @failed_rules,@prompt)
            """);
        Bind(command, fence, request);
        command.Parameters.AddWithValue("context_hash", input.Input.ContextHash);
        command.Parameters.AddWithValue("authorization", input.AuthorizationReceipt);
        command.Parameters.AddWithValue("failed_rules", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(validation.Issues.Select(i => i.RuleId).Distinct(StringComparer.Ordinal)));
        command.Parameters.AddWithValue("prompt", prompt);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    internal async Task<bool> RecordRejectionAsync(AgentJobFence fence, AnalysisAcceptanceRequest request,
        AuthorizedAnalysisInput input, AnalysisValidationResult result, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT report_analysis.record_analysis_rejection(@job,@attempt,@token,@report,@candidate,
                @generation_call,@generation_hash,@review,@review_call,@review_hash,@context_hash,@authorization,
                @failed_rules,@semantic_reason)
            """);
        Bind(command, fence, request);
        command.Parameters.AddWithValue("context_hash", input.Input.ContextHash);
        command.Parameters.AddWithValue("authorization", input.AuthorizationReceipt);
        command.Parameters.AddWithValue("failed_rules", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(result.Issues.Select(issue => issue.RuleId).Distinct(StringComparer.Ordinal)));
        command.Parameters.AddWithValue("semantic_reason", NpgsqlDbType.Text,
            (object?)result.Review?.Verdict ?? DBNull.Value);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private static void Bind(NpgsqlCommand command, AgentJobFence fence, AnalysisAcceptanceRequest request)
    {
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("report", request.ReportId);
        command.Parameters.AddWithValue("candidate", request.CandidateRef);
        command.Parameters.AddWithValue("generation_call", request.GenerationCall);
        command.Parameters.AddWithValue("generation_hash", ReportModelRequestBinding.Hash(request.GenerationRequest));
        command.Parameters.AddWithValue("review", NpgsqlDbType.Text, (object?)request.ReviewRef ?? DBNull.Value);
        command.Parameters.AddWithValue("review_call", NpgsqlDbType.Uuid, (object?)request.ReviewCall ?? DBNull.Value);
        command.Parameters.AddWithValue("review_hash", NpgsqlDbType.Text, request.ReviewRequest is null
            ? DBNull.Value : (object)ReportModelRequestBinding.Hash(request.ReviewRequest));
    }

    private static async Task<AcceptedAnalysis?> ReadResultAsync(NpgsqlCommand command,
        CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new(reader.GetString(0), reader.GetString(1)) : null;
    }
}
