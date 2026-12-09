using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Serialization;
using OrgPilot.ChartPresentation.Validation;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Signals;

namespace OrgPilot.BackgroundWorker.Persistence;

internal sealed class DailyAnalyticsRunStore(DailyAnalyticsDbContext db, ILogger<DailyAnalyticsRunStore> logger) : IDailyAnalyticsRunStore
{
    private static readonly JsonSerializerOptions ReportJson = new()
    {
        Converters = { new JsonStringEnumConverter<SignalStatus>(JsonNamingPolicy.CamelCase) }
    };

    public async Task<DailyAnalyticsState> ReadStateAsync(string resultId, CancellationToken cancellationToken)
    {
        var result = await db.Set<StoredDailyAnalyticsRun>().AsNoTracking().SingleOrDefaultAsync(r => r.Id == resultId, cancellationToken)
            ?? throw new InvalidDataException("The preceding daily analytics result was not found.");
        var episodes = await db.Set<StoredSignalEpisode>().AsNoTracking().Where(e => e.ResultId == resultId)
            .Select(e => new SignalEpisode(e.EpisodeId, e.Key, e.OwnerId, e.ScopeId, e.OpenedDay, e.FirstValue, e.LastValue,
                e.Severity, e.WarningDays, e.EscalationHistory, e.LastObservedDay)).ToArrayAsync(cancellationToken);
        return new(result.Id, result.ReportDay, result.Cutoff, episodes);
    }

    public async Task SaveAsync(DailyAnalyticsResult result, CancellationToken cancellationToken,
        IReadOnlyList<ReportChartSet>? chartSets = null)
    {
        using var activity = new Activity("analytics.persist-report-evidence").SetIdFormat(ActivityIdFormat.W3C).Start();
        var traceId = activity.TraceId.ToHexString();
        await SaveSharedResultAsync(result, cancellationToken);

        var failures = new List<ManagerReportFailure>();
        foreach (var report in result.Reports)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var managerId = report.Candidate.Scope.ManagerId;
            try
            {
                await SaveReportAsync(result.Id, report, traceId,
                    chartSets?.SingleOrDefault(set => set.ReportId == report.Candidate.Id), cancellationToken);
            }
            catch (InvalidDataException)
            {
                failures.Add(new(managerId, "content-mismatch", false));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                && ex is NpgsqlException or TimeoutException)
            {
                var canRetry = ex is NpgsqlException { IsTransient: true } or TimeoutException;
                failures.Add(new(managerId, canRetry ? "transient-error" : "write-failed", canRetry));
            }
        }

        if (failures.Count > 0)
        {
            throw new IncompleteManagerReportsException(result.Id, failures);
        }
    }

    private async Task SaveSharedResultAsync(DailyAnalyticsResult result, CancellationToken cancellationToken)
    {
        // The fingerprint describes the complete deterministic output, even when some reports are yet to be saved.
        var hash = IntakeFingerprint.Of(result);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO report_evidence.daily_results
                ("Id", "SnapshotId", "PredecessorId", "PolicyVersion", "ReportDay", "Cutoff", "ContentHash", "TraceId")
            VALUES ({result.Id}, {result.SnapshotId}, {result.PredecessorId}, {result.PolicyVersion},
                {result.ReportDay}, {result.Cutoff}, {hash}, {Activity.Current?.TraceId.ToString() ?? ""})
            ON CONFLICT ("Id") DO NOTHING
            """, cancellationToken);
        if (inserted == 0)
        {
            var existingHash = await db.Set<StoredDailyAnalyticsRun>().AsNoTracking().Where(r => r.Id == result.Id)
                .Select(r => r.ContentHash).SingleAsync(cancellationToken);
            if (existingHash != hash)
            {
                throw new InvalidDataException("Reprocessing produced content that differs from the stored daily analytics result.");
            }

            await transaction.CommitAsync(cancellationToken);
            return;
        }

        db.AddRange(result.Workflows.Select(w => new StoredWorkflowObservation(result.Id, w.Id, w.WorkflowId, w.Name,
            w.Stage, w.Label, w.ScopeId, w.OwnerId, w.WorkflowOwnerId, w.OwnerKpiId, w.SlaHours, w.SlaByPromise,
            w.TargetMedianHours, w.Completed, w.MedianHours, w.WithinSla, w.SlaPopulation, w.Backlog, w.Overdue,
            w.Abandoned, w.Slow, w.HasOverdue, JsonSerializer.Serialize(w.Sources))));
        db.AddRange(result.Signals.Episodes.Select(e => new StoredSignalEpisode(result.Id, e.Id, e.Key, e.OwnerId,
            e.ScopeId, e.OpenedDay, e.FirstValue, e.LastValue, e.Severity, e.WarningDays, e.EscalationHistory,
            e.LastObservedDay)));
        db.AddRange(result.Signals.Occurrences.Select(occurrence =>
        {
            var s = occurrence.Condition;
            return new StoredSignalOccurrence(result.Id, occurrence.EpisodeId, s.Key, s.KpiId, s.Dimension,
                s.Kind, s.ScopeId, s.OwnerId, s.Direction, s.Value, s.Deviation, s.Severity, s.EscalateAfterDays,
                s.ExecutiveWarning, s.Population, s.CauseReference, s.Evidence.QueryId,
                s.Evidence.WorkflowObservationId, s.Evidence.FollowUpId, s.Evidence.ObservedOn);
        }));
        db.AddRange(result.Signals.Recipients.Select(view => new StoredSignalRecipient(result.Id, view.EpisodeId,
            view.ManagerId, view.Status)));
        db.AddRange(result.Signals.Escalations.Select(e => new StoredSignalEscalation(result.Id, e.EpisodeId,
            e.ManagerId, e.Reasons)));
        db.AddRange(result.Signals.Suppressions.Select(s => new StoredSignalSuppression(result.Id, s.EpisodeId,
            s.ManagerId, s.Reason)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task SaveReportAsync(string resultId, InternalReport report, string traceId,
        ReportChartSet? chartSet, CancellationToken cancellationToken)
    {
        var scope = report.Candidate.Scope;
        var candidate = JsonSerializer.Serialize(report.Candidate, ReportJson);
        var evidence = JsonSerializer.Serialize(report.Evidence, ReportJson);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO report_evidence.internal_reports
                ("ResultId", "ManagerId", "ScopeId", "OrganizationVersion", "ReportId", "EvidenceId",
                 "Candidate", "Evidence", "TraceId")
            VALUES ({resultId}, {scope.ManagerId}, {scope.EntityId}, {scope.OrganizationVersion},
                {report.Candidate.Id}, {report.Evidence.Id}, CAST({candidate} AS jsonb), CAST({evidence} AS jsonb), {traceId})
            ON CONFLICT ("ResultId", "ManagerId") DO NOTHING
            """, cancellationToken);
        if (inserted == 0)
        {
            var identical = await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS (
                    SELECT 1 FROM report_evidence.internal_reports
                    WHERE "ResultId" = {resultId} AND "ManagerId" = {scope.ManagerId}
                        AND "ScopeId" = {scope.EntityId} AND "OrganizationVersion" = {scope.OrganizationVersion}
                        AND "ReportId" = {report.Candidate.Id} AND "EvidenceId" = {report.Evidence.Id}
                        AND "Candidate" = CAST({candidate} AS jsonb) AND "Evidence" = CAST({evidence} AS jsonb)
                ) AS "Value"
                """).SingleAsync(cancellationToken);
            if (!identical)
            {
                throw new InvalidDataException("Reprocessing produced different content for a stored manager report.");
            }
        }

        // A chart set belongs to the first successful insert of this immutable candidate.
        // Do not backfill an earlier report or regenerate it when policy settings change.
        if (inserted != 0 && chartSet is not null)
        {
            await transaction.CreateSavepointAsync("report_chart_set", cancellationToken);
            try
            {
                if (chartSet.ManagerId != scope.ManagerId || chartSet.ScopeId != scope.EntityId ||
                    chartSet.SnapshotId != report.Evidence.SnapshotId || chartSet.EvidenceId != report.Evidence.Id ||
                    chartSet.VersionRef != "report-version/" + report.Candidate.Id)
                {
                    throw new InvalidDataException("Chart set identity does not match pinned report.");
                }

                var bundle = new ChartBundle(chartSet.Policy, chartSet.Charts, chartSet.UnavailableCharts);
                var source = new ChartSource("report", report.Candidate.Id, chartSet.VersionRef,
                    scope.EntityId, report.Evidence.SnapshotId);
                var queries = report.Evidence.QueryIds.ToHashSet(StringComparer.Ordinal);
                if (ChartSpecValidator.ValidateBundle(bundle, source, report.Evidence.Id, queries) is not null)
                {
                    throw new InvalidDataException("Chart bundle does not match pinned report evidence.");
                }

                var bytes = ChartSpecSerializer.SerializeBundle(bundle);
                db.Add(new StoredReportChartSet(resultId, scope.ManagerId, report.Candidate.Id,
                    chartSet.VersionRef, scope.EntityId, chartSet.SnapshotId, chartSet.EvidenceId,
                    chartSet.Policy.EffectiveVersion, Encoding.UTF8.GetString(bytes),
                    Convert.ToHexStringLower(SHA256.HashData(bytes))));
                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
                await transaction.ReleaseSavepointAsync("report_chart_set", cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
                ex is DbUpdateException or InvalidDataException or JsonException or NpgsqlException or ArgumentOutOfRangeException)
            {
                // Report publication and formal export must not depend on successful chart persistence.
                // If rollback itself fails the existing report retry path handles the failed transaction.
                await transaction.RollbackToSavepointAsync("report_chart_set", cancellationToken);
                db.ChangeTracker.Clear();
                logger.LogWarning("The optional chart set could not be stored; canonical report is retained.");
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
