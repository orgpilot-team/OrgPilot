using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OrgPilot.ChartPresentation.Serialization;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record PublishedReportVersion(string VersionRef, string Payload, string Hash, string TraceId);

// Publication is durable before a filesystem export. The formal artifact and its validation
// receipt are immutable, and a retry recovers those exact bytes.
internal sealed class ReportPublisher(NpgsqlDataSource source, SubmissionSchemas schemas, ReportEvidenceService evidence)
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

        string? chartJson = null;
        string? chartHash = null;
        try
        {
            // Chart content is optional. Read from the independently verified, pinned report source,
            // never from a model response or caller-supplied chart values.
            var bundle = await evidence.ReadValidatedChartBundleForActorAsync(new(report.ActorId),
                report.Snapshot, report.ScopeId, report.Id, token);
            if (bundle is not null)
            {
                var bytes = ChartSpecSerializer.SerializeBundle(bundle);
                chartJson = Encoding.UTF8.GetString(bytes);
                chartHash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            }
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is NpgsqlException or TimeoutException or JsonException or InvalidDataException or ArgumentOutOfRangeException)
        {
            // Failure of the optional chart projection does not change the formal report.
        }

        var function = predecessorRef is null ? "publish_report_version" : "publish_restated_report";
        await using var command = source.CreateCommand(
            $"SELECT * FROM report_analysis.{function}(@run,@report,@previous,@payload,@hash,@trace,@chart_json,@chart_hash)");
        command.Parameters.AddWithValue("run", runId);
        command.Parameters.AddWithValue("report", report.Id);
        command.Parameters.AddWithValue("previous", NpgsqlDbType.Text, (object?)predecessorRef ?? DBNull.Value);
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
