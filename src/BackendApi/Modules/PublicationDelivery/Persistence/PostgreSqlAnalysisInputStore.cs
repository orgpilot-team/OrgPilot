using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record StoredAnalysisInput(string InputJson, string ContextHash);

internal sealed class PostgreSqlAnalysisInputStore(NpgsqlDataSource dataSource)
{
    internal async Task<StoredAnalysisInput?> StoreAsync(AgentJobFence fence, PreparedAnalysisInput input,
        Guid receipt, CancellationToken cancellationToken)
    {
        if (!ReportMessageSchema.IsValid("AnalysisInput", input.InputJson))
        {
            return null;
        }

        await using var command = dataSource.CreateCommand("""
            SELECT input_json, context_hash
            FROM report_analysis.store_analysis_input(@job,@attempt,@token,@input,@provenance,@receipt)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("input", NpgsqlDbType.Jsonb, input.InputJson);
        command.Parameters.AddWithValue("provenance", NpgsqlDbType.Jsonb, input.ProvenanceJson);
        command.Parameters.AddWithValue("receipt", receipt);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? new(reader.GetString(0), reader.GetString(1)) : null;
    }
}
