using System.Security.Cryptography;
using System.Text;
using Npgsql;
using NpgsqlTypes;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class PostgreSqlReportPublicationStore(NpgsqlDataSource source) : IReportPublicationStore
{
    public async Task<PublishedReportVersion?> ReadAsync(string runId, string reportId,
        CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT * FROM report_analysis.read_published_report(@run,@report)
            """);
        command.Parameters.AddWithValue("run", runId);
        command.Parameters.AddWithValue("report", reportId);
        return await ReadAsync(command, token);
    }

    public async Task<PublishedReportVersion> PublishAsync(string runId, string reportId, string payload,
        string traceId, string? predecessorRef, string? chartJson, string? chartHash, string? selectedOptions,
        CancellationToken token)
    {
        if (selectedOptions is not null && predecessorRef is not null)
        {
            throw new InvalidDataException("Restatement publication does not accept selected proposal sources.");
        }

        var function = predecessorRef is null ? "publish_report_version" : "publish_restated_report";
        await using var command = source.CreateCommand(selectedOptions is null
            ? $"SELECT * FROM report_analysis.{function}(@run,@report,@previous,@payload,@hash,@trace,@chart_json,@chart_hash)"
            : "SELECT * FROM report_analysis.publish_report_with_proposal_sources(@run,@report,@payload,@hash,@trace,@chart_json,@chart_hash,@options)");
        command.Parameters.AddWithValue("run", runId);
        command.Parameters.AddWithValue("report", reportId);
        if (selectedOptions is null)
        {
            command.Parameters.AddWithValue("previous", NpgsqlDbType.Text, (object?)predecessorRef ?? DBNull.Value);
        }
        else
        {
            command.Parameters.AddWithValue("options", NpgsqlDbType.Jsonb, selectedOptions);
        }
        command.Parameters.AddWithValue("payload", payload);
        command.Parameters.AddWithValue("hash", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload))));
        command.Parameters.AddWithValue("trace", traceId);
        command.Parameters.AddWithValue("chart_json", NpgsqlDbType.Text, (object?)chartJson ?? DBNull.Value);
        command.Parameters.AddWithValue("chart_hash", NpgsqlDbType.Text, (object?)chartHash ?? DBNull.Value);
        return await ReadAsync(command, token) ??
            throw new InvalidDataException("Publication returned no durable version.");
    }

    private static async Task<PublishedReportVersion?> ReadAsync(NpgsqlCommand command, CancellationToken token)
    {
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
        {
            return null;
        }

        var saved = new PublishedReportVersion(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3));
        if (saved.Hash != Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(saved.Payload))))
        {
            throw new InvalidDataException("Published payload hash does not match.");
        }

        return saved;
    }
}
