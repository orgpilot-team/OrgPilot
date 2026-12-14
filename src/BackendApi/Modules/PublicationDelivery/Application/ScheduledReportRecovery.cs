using System.Text.Json;
using Npgsql;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record ReportRecoveryEntry(string ReportId, int ReportDay, string Status, string? VersionRef,
    string? FailureCode = null);

internal sealed record ReportRecoveryPreview(string ReportId, int ReportDay, string SnapshotId, string Status,
    string? Payload, string? ChartBundleJson, string? FailureCode = null);

internal sealed class ScheduledReportRecovery(PostgreSqlScheduledReportStore store,
    ScheduledReportCompletion scheduled, ReportPublisher publisher, ILogger<ScheduledReportRecovery> logger)
{
    internal async Task<IReadOnlyList<ReportRecoveryEntry>?> RecoverAsync(string replayId, int drop, string manager,
        bool restatement, CancellationToken token)
    {
        if (await ReadPlanAsync(replayId, drop, manager, restatement, token) is not { } plan)
        {
            return null;
        }

        var results = new List<ReportRecoveryEntry>();
        foreach (var (report, predecessor) in plan.Reports)
        {
            try
            {
                if (await publisher.ReadExistingRecoveryAsync(plan.RunId, report.Id, token) is { } existing)
                {
                    results.Add(new(report.Id, report.ReportDay, "already-published", existing.VersionRef));
                    continue;
                }

                var artifact = await scheduled.RenderExistingAsync(plan.RunId, report, restatement, token);
                if (artifact is null)
                {
                    results.Add(new(report.Id, report.ReportDay, "failed", null, "authorized-evidence-unavailable"));
                    continue;
                }

                var saved = await publisher.PublishAsync(plan.RunId, report, artifact.Rendered.Payload, artifact.TraceId,
                    artifact.Numbers, token, predecessor, artifact.Rendered.SelectedOptions, recovery: true);
                results.Add(new(report.Id, report.ReportDay, "available", saved.VersionRef));
            }
            catch (Exception error) when (!token.IsCancellationRequested && FailureCode(error) is not null)
            {
                var code = FailureCode(error);
                logger.LogWarning("Recovery of report {ReportId} on day {ReportDay} failed with {FailureCode}.",
                    report.Id, report.ReportDay, code);
                results.Add(new(report.Id, report.ReportDay, "failed", null, code));
            }
        }

        return results;
    }

    internal async Task<IReadOnlyList<ReportRecoveryPreview>?> PreviewAsync(string replayId, int drop, string manager,
        bool restatement, CancellationToken token)
    {
        if (await ReadPlanAsync(replayId, drop, manager, restatement, token) is not { } plan)
        {
            return null;
        }

        var results = new List<ReportRecoveryPreview>();
        foreach (var (report, _) in plan.Reports)
        {
            try
            {
                var artifact = await scheduled.RenderExistingAsync(plan.RunId, report, restatement, token);
                if (artifact is null)
                {
                    results.Add(new(report.Id, report.ReportDay, report.Snapshot.Id, "failed", null, null,
                        "authorized-evidence-unavailable"));
                    continue;
                }

                var validated = await publisher.ValidateAsync(report, artifact.Rendered.Payload, artifact.Numbers, token);
                results.Add(new(report.Id, report.ReportDay, report.Snapshot.Id, "validated", artifact.Rendered.Payload,
                    validated.ChartBundleJson));
            }
            catch (Exception error) when (!token.IsCancellationRequested && FailureCode(error) is not null)
            {
                results.Add(new(report.Id, report.ReportDay, report.Snapshot.Id, "failed", null, null, FailureCode(error)));
            }
        }

        return results;
    }

    private async Task<RecoveryPlan?> ReadPlanAsync(string replayId, int drop, string manager, bool restatement,
        CancellationToken token)
    {
        if (await store.ReadRecoveryRunAsync(replayId, drop, token) is not { } runId)
        {
            return null;
        }

        var reports = restatement
            ? (await store.ReadRestatementsAsync(runId, token)).Select(row => (row.Report, Previous: (string?)row.PreviousRef))
            : (await store.ReadReportsAsync(runId, token)).Select(row => (Report: row, Previous: (string?)null));
        return new(runId, reports.Where(row => row.Report.ActorId == manager).ToArray());
    }

    private static string? FailureCode(Exception error) => error switch
    {
        PostgresException { SqlState: "22023" or "55000" or "23505" } => "publication-conflict",
        PostgresException { SqlState: "42501" } => "recovery-not-enabled",
        NpgsqlException or IOException or TimeoutException => "storage-unavailable",
        InvalidDataException or InvalidOperationException or JsonException => "report-validation-failed",
        _ => null
    };

    private sealed record RecoveryPlan(string RunId, IReadOnlyList<(ScheduledReport Report, string? Previous)> Reports);
}
