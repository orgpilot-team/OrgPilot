using Npgsql;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class PostgreSqlSubmissionReceiptStore(NpgsqlDataSource dataSource) : ISubmissionReceiptStore
{
    public async Task<bool> ReserveAsync(string path, string artifactRef, string hash, string traceId,
        CancellationToken token)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT submission.reserve_export(@path,@artifact,@hash,@trace)");
        Bind(command, path, artifactRef, hash);
        command.Parameters.AddWithValue("trace", traceId);
        return await command.ExecuteScalarAsync(token) is true;
    }

    public async Task<ExportReceipt?> CompleteAsync(string path, string artifactRef, string hash,
        CancellationToken token)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT trace_id, exported_at FROM submission.complete_export(@path,@artifact,@hash)");
        Bind(command, path, artifactRef, hash);
        await using var reader = await command.ExecuteReaderAsync(token);
        return await reader.ReadAsync(token)
            ? new(path, artifactRef, hash, reader.GetString(0), reader.GetFieldValue<DateTimeOffset>(1))
            : null;
    }

    private static void Bind(NpgsqlCommand command, string path, string artifactRef, string hash)
    {
        command.Parameters.AddWithValue("path", path);
        command.Parameters.AddWithValue("artifact", artifactRef);
        command.Parameters.AddWithValue("hash", hash);
    }
}
