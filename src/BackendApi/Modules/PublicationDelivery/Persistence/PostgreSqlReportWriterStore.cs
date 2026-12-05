using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class PostgreSqlReportWriterStore(NpgsqlDataSource source)
{
    internal async Task<IReadOnlyList<AcceptedWriterInsight>> ReadInsightsAsync(AgentJobFence fence,
        Guid evidenceReceipt, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT w.block_id,w.episode_id,w.output_json,p.metrics::text
            FROM report_analysis.read_writer_insights(@job,@attempt,@token,@receipt) w
            JOIN report_analysis.read_writer_metric_proofs(@job,@attempt,@token,@receipt) p USING (block_id)
            """);
        AddFence(command, fence, evidenceReceipt);
        var insights = new List<AcceptedWriterInsight>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            using var output = JsonDocument.Parse(reader.GetString(2));
            using var proofs = JsonDocument.Parse(reader.GetString(3));
            insights.Add(new(reader.GetString(0), reader.GetString(1), output.RootElement.Clone(),
                proofs.RootElement.Clone()));
        }

        return insights;
    }

    internal async Task<StoredAnalysisInput?> StoreInputAsync(AgentJobFence fence, Guid evidenceReceipt, string input,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT input_json, context_hash
            FROM report_analysis.store_writer_input(@job,@attempt,@token,@receipt,@input)
            """);
        AddFence(command, fence, evidenceReceipt);
        command.Parameters.AddWithValue("input", NpgsqlDbType.Jsonb, input);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new(reader.GetString(0), reader.GetString(1)) : null;
    }

    internal async Task<AcceptedAnalysis?> AcceptAsync(AgentJobFence fence, Guid evidenceReceipt,
        AnalysisAcceptanceRequest request, string contextHash, CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT result_ref, receipt_ref FROM report_analysis.accept_writer(@job,@attempt,@token,@receipt,
                @candidate,@generation,@generation_hash,@review,@review_call,@review_hash,@context_hash)
            """);
        BindCandidate(command, fence, evidenceReceipt, request, contextHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new(reader.GetString(0), reader.GetString(1)) : null;
    }

    internal async Task<AnalysisCorrectionPlan?> PrepareCorrectionAsync(AgentJobFence fence, Guid evidenceReceipt,
        AnalysisAcceptanceRequest request, string contextHash, IReadOnlyList<ReportRuleIssue> issues, string prompt,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT * FROM report_analysis.prepare_writer_correction(@job,@attempt,@token,@receipt,
                @candidate,@generation,@generation_hash,@review,@review_call,@review_hash,@context_hash,@rules,@prompt)
            """);
        BindCandidate(command, fence, evidenceReceipt, request, contextHash);
        command.Parameters.AddWithValue("rules", NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(issues.Select(issue => issue.RuleId).Distinct(StringComparer.Ordinal)));
        command.Parameters.AddWithValue("prompt", prompt);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3)) : null;
    }

    private static void BindCandidate(NpgsqlCommand command, AgentJobFence fence, Guid evidenceReceipt,
        AnalysisAcceptanceRequest request, string contextHash)
    {
        AddFence(command, fence, evidenceReceipt);
        command.Parameters.AddWithValue("candidate", request.CandidateRef);
        command.Parameters.AddWithValue("generation", request.GenerationCall);
        command.Parameters.AddWithValue("generation_hash", ReportModelRequestBinding.Hash(request.GenerationRequest));
        command.Parameters.AddWithValue("review", NpgsqlDbType.Text, (object?)request.ReviewRef ?? DBNull.Value);
        command.Parameters.AddWithValue("review_call", NpgsqlDbType.Uuid, (object?)request.ReviewCall ?? DBNull.Value);
        command.Parameters.AddWithValue("review_hash", NpgsqlDbType.Text, request.ReviewRequest is { } review
            ? ReportModelRequestBinding.Hash(review) : DBNull.Value);
        command.Parameters.AddWithValue("context_hash", contextHash);
    }

    private static void AddFence(NpgsqlCommand command, AgentJobFence fence, Guid evidenceReceipt)
    {
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("receipt", evidenceReceipt);
    }
}
