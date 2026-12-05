using Npgsql;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class PostgreSqlReportGenerationStore(NpgsqlDataSource dataSource)
{
    internal async Task<StoredGenerationBinding?> ReadAsync(AgentJobFence fence, string candidateRef,
        Guid callId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT g.*, NULL::text, 1, NULL::text
            FROM report_analysis.read_generation_binding(@job,@attempt,@token,@candidate,@call) g
            UNION ALL
            SELECT * FROM report_analysis.read_correction_binding(@job,@attempt,@token,@candidate,@call)
            UNION ALL
            SELECT * FROM report_analysis.read_writer_correction(@job,@attempt,@token,@candidate,@call)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("candidate", candidateRef);
        command.Parameters.AddWithValue("call", callId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
            reader.GetString(7), reader.GetGuid(8), reader.GetString(9), reader.GetString(10),
            reader.GetInt32(11), reader.GetString(12), reader.IsDBNull(13) ? null : reader.GetString(13),
            reader.GetInt32(14), reader.IsDBNull(15) ? null : reader.GetString(15));
    }
}
