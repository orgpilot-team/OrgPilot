using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record PublishedReportVersion(string VersionRef, string Payload, string Hash, string TraceId);

// Publication is durable before a filesystem export. The formal artifact and its validation
// receipt are immutable, and a retry recovers those exact bytes.
internal sealed class ReportPublisher(NpgsqlDataSource source, SubmissionSchemas schemas)
{
    internal async Task<PublishedReportVersion?> ReadAsync(string runId, string reportId,
        CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT * FROM report_analysis.read_published_report(@run,@report)
            """);
        command.Parameters.AddWithValue("run", runId);
        command.Parameters.AddWithValue("report", reportId);
        return await ReadAsync(command, token);
    }

    internal async Task<PublishedReportVersion> PublishAsync(string runId, ScheduledReport report, string payload,
        string traceId, IReadOnlyList<ReportEvidenceNumber> numbers, CancellationToken token,
        string? predecessorRef = null)
    {
        using var json = JsonDocument.Parse(payload);
        if (!schemas.IsValid("brief_schema.json", json.RootElement) ||
            json.RootElement.GetProperty("manager_id").GetString() != report.ActorId ||
            json.RootElement.GetProperty("report_day").GetInt32() != report.ReportDay ||
            !FormalBriefNumbers.Matches(json.RootElement, numbers))
        {
            throw new InvalidDataException("A report must satisfy its formal identity and evidence before publication.");
        }

        var function = predecessorRef is null ? "publish_report_version" : "publish_restated_report";
        await using var command = source.CreateCommand(
            $"SELECT * FROM report_analysis.{function}(@run,@report,@previous,@payload,@hash,@trace)");
        command.Parameters.AddWithValue("run", runId);
        command.Parameters.AddWithValue("report", report.Id);
        command.Parameters.AddWithValue("previous", NpgsqlDbType.Text, (object?)predecessorRef ?? DBNull.Value);
        command.Parameters.AddWithValue("payload", payload);
        command.Parameters.AddWithValue("hash", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload))));
        command.Parameters.AddWithValue("trace", traceId);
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
