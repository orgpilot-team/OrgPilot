using Npgsql;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class PostgreSqlReportReviewStore(NpgsqlDataSource dataSource)
{
    internal async Task<StoredReviewBinding?> ReadAsync(AgentJobFence fence, string candidateRef,
        string reviewRef, Guid callId, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT * FROM report_analysis.read_review_binding(@job,@attempt,@token,@candidate,@review,@call)
            """);
        command.Parameters.AddWithValue("job", fence.JobId);
        command.Parameters.AddWithValue("attempt", fence.AttemptNumber);
        command.Parameters.AddWithValue("token", fence.LeaseToken);
        command.Parameters.AddWithValue("candidate", candidateRef);
        command.Parameters.AddWithValue("review", reviewRef);
        command.Parameters.AddWithValue("call", callId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetInt32(6),
            reader.GetString(7), reader.GetString(8), reader.GetString(9), reader.GetGuid(10),
            reader.GetString(11), reader.GetString(12), reader.GetInt32(13), reader.GetString(14));
    }
}
