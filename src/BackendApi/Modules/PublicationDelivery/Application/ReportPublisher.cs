using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OrgPilot.ChartPresentation.Serialization;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record PublishedReportVersion(string VersionRef, string Payload, string Hash, string TraceId);

internal sealed record FinalReportValidation(string EvidenceId, string SnapshotId, string ActorId, string ScopeId,
    string OrganizationVersion, string PolicyVersion, string ConfigurationVersion, int ReportDay,
    string ValidatorVersion);

internal sealed record ValidatedReportArtifact(FinalReportValidation Receipt, string? ChartBundleJson, string? ChartBundleHash);

// Publication is durable before a filesystem export. The formal artifact and its validation
// receipt are immutable, and a retry recovers those exact bytes.
internal sealed class ReportPublisher(IReportPublicationStore store, SubmissionSchemas schemas, ReportEvidenceService evidence)
{
    internal Task<PublishedReportVersion?> ReadAsync(string runId, string reportId, CancellationToken token) =>
        store.ReadAsync(runId, reportId, token);

    internal Task<PublishedReportVersion?> ReadExistingRecoveryAsync(string runId, string reportId, CancellationToken token) =>
        store.ReadExistingRecoveryAsync(runId, reportId, token);

    internal async Task<PublishedReportVersion> PublishAsync(string runId, ScheduledReport report, string payload,
        string traceId, IReadOnlyList<ReportEvidenceNumber> numbers, CancellationToken token,
        string? predecessorRef = null, IReadOnlyList<SelectedReportOption>? selectedOptions = null,
        bool recovery = false)
    {
        var validated = await ValidateAsync(report, payload, numbers, token);
        return await store.PublishAsync(runId, report.Id, payload, traceId, validated.Receipt, predecessorRef,
            validated.ChartBundleJson, validated.ChartBundleHash,
            selectedOptions is { Count: > 0 } ? JsonSerializer.Serialize(selectedOptions) : null, token, recovery);
    }

    internal async Task<ValidatedReportArtifact> ValidateAsync(ScheduledReport report, string payload,
        IReadOnlyList<ReportEvidenceNumber> numbers, CancellationToken token)
    {
        using var json = JsonDocument.Parse(payload);
        if (!schemas.IsValid("brief_schema.json", json.RootElement) ||
            json.RootElement.GetProperty("manager_id").GetString() != report.ActorId ||
            json.RootElement.GetProperty("report_day").GetInt32() != report.ReportDay ||
            !FormalBriefNumbers.Matches(json.RootElement, numbers))
        {
            throw new InvalidDataException("A report must satisfy its formal identity and evidence before publication.");
        }

        var actor = new AuthenticatedManager(report.ActorId);
        var read = await evidence.ReadForActorAsync(actor, report.Snapshot, report.ScopeId, report.Id, null, token);
        if (read is not { Outcome: "available" or "data_unavailable", Evidence: { } authorized } ||
            authorized.ReportId != report.Id || authorized.Snapshot != report.Snapshot ||
            !await VerifyNumbersAsync(actor, authorized, numbers, token))
        {
            throw new InvalidDataException("Publication evidence is unavailable or unauthorized for this report.");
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

        var validation = new FinalReportValidation(authorized.EvidenceId, report.Snapshot.Id, report.ActorId,
            report.ScopeId, report.Snapshot.OrganizationVersion, report.Snapshot.PolicyVersion,
            report.ConfigurationVersion, report.ReportDay, "formal-brief-v1");
        return new(validation, chartJson, chartHash);
    }

    private async Task<bool> VerifyNumbersAsync(AuthenticatedManager actor, ScopedReportEvidence authorized,
        IReadOnlyList<ReportEvidenceNumber> numbers, CancellationToken token)
    {
        // Canonical values already passed the scoped evidence read. Remaining values must
        // match independently authorized registered observations, including their query IDs.
        foreach (var number in numbers.Except(authorized.Numbers))
        {
            var selection = new RegisteredMetricSelection(number.ScopeId, [number.Measure], number.Period,
                number.Period, number.DimensionType, number.DimensionValue, RegisteredMetricSelection.MaximumRecords);
            var read = await evidence.ReadRegisteredMetricsForActorAsync(actor, authorized.Snapshot, selection, null, token);
            if (read is not { Outcome: "available", Truncated: false } || !read.Rows.Any(row =>
                row.Metric is { } metric && metric.ScopeId == number.ScopeId && metric.KpiId == number.Measure &&
                metric.Period == number.Period && metric.Value == number.Value && metric.QueryId == number.SourceQueryId &&
                metric.DimensionType == number.DimensionType && metric.DimensionValue == number.DimensionValue))
            {
                return false;
            }
        }

        return true;
    }
}
