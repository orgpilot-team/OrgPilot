using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Signals;

namespace OrgPilot.BackgroundWorker.Persistence;

internal sealed class DailyAnalyticsRunStore(DailyAnalyticsDbContext db) : IDailyAnalyticsRunStore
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

    public async Task SaveAsync(DailyAnalyticsResult result, CancellationToken cancellationToken)
    {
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
        db.AddRange(result.Reports.Select(r => new StoredReport(result.Id, r.Candidate.Scope.ManagerId,
            r.Candidate.Scope.EntityId, r.Candidate.Scope.OrganizationVersion, r.Candidate.Id, r.Evidence.Id,
            JsonSerializer.Serialize(r.Candidate, ReportJson), JsonSerializer.Serialize(r.Evidence, ReportJson))));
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
}
