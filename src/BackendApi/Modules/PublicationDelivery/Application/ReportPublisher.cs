using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OrgPilot.ChartPresentation.Serialization;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record PublishedReportVersion(string VersionRef, string Payload, string Hash, string TraceId);

// Publication is durable before a filesystem export. The formal artifact and its validation
// receipt are immutable, and a retry recovers those exact bytes.
internal sealed class ReportPublisher(IReportPublicationStore store, SubmissionSchemas schemas, ReportEvidenceService evidence)
{
    internal Task<PublishedReportVersion?> ReadAsync(string runId, string reportId, CancellationToken token) =>
        store.ReadAsync(runId, reportId, token);

    internal async Task<PublishedReportVersion> PublishAsync(string runId, ScheduledReport report, string payload,
        string traceId, IReadOnlyList<ReportEvidenceNumber> numbers, CancellationToken token,
        string? predecessorRef = null, IReadOnlyList<SelectedReportOption>? selectedOptions = null)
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

        return await store.PublishAsync(runId, report.Id, payload, traceId, predecessorRef, chartJson, chartHash,
            selectedOptions is { Count: > 0 } ? JsonSerializer.Serialize(selectedOptions) : null, token);
    }
}
