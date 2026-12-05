using Npgsql;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record SupplementaryEvidenceReservation(string Status, string? RequestId);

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
}
