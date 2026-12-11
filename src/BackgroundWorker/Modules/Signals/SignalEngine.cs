using System.Globalization;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;

namespace OrgPilot.BackgroundWorker.Modules.Signals;

public enum SignalStatus
{
    New = 1,
    Ongoing,
    Escalated
}

public enum SignalSeverity
{
    Warning = 1,
    Critical
}

[Flags]
public enum EscalationReason
{
    None = 0,
    Critical = 1,
    WarningDuration = 2,
    Deterioration = 4,
    WorkflowOrOrganization = 8
}

public sealed record SignalEvidence(string? QueryId, string? WorkflowObservationId, string? FollowUpId, DateOnly? ObservedOn = null);

public sealed record SignalCondition(string Key, string? KpiId, string? Dimension, string Kind, string ScopeId,
    string OwnerId, int Direction, decimal Value, decimal Deviation, SignalSeverity Severity, int EscalateAfterDays,
    bool ExecutiveWarning, int? Population, string? CauseReference, SignalEvidence Evidence);

public sealed record SignalAssessment(string Key, SignalCondition? Condition, bool Observed);

public sealed record SignalEpisode(string Id, string Key, string OwnerId, string ScopeId, int OpenedDay,
    decimal FirstValue, decimal LastValue, SignalSeverity Severity, int WarningDays, EscalationReason EscalationHistory,
    int LastObservedDay);

public sealed record SignalOccurrence(string EpisodeId, SignalCondition Condition);
public sealed record SignalRecipientView(string EpisodeId, string ManagerId, SignalStatus Status);
public sealed record SignalEscalation(string EpisodeId, string ManagerId, EscalationReason Reasons);
public sealed record SignalSuppression(string EpisodeId, string ManagerId, string Reason);

public sealed record SignalDay(IReadOnlyList<SignalEpisode> Episodes, IReadOnlyList<SignalOccurrence> Occurrences,
    IReadOnlyList<SignalRecipientView> Recipients, IReadOnlyList<SignalEscalation> Escalations,
    IReadOnlyList<SignalSuppression> Suppressions);

public static class SignalEngine
{
    public static IReadOnlyList<SignalAssessment> ObserveReportKpi(KpiDefinition definition, KpiRun run,
        DailySnapshot snapshot, IReadOnlyDictionary<DateOnly, int> monthDays, IReadOnlySet<DateOnly> holidays,
        ReportOrganization organization, IReadOnlyList<WorkflowObservation> workflows)
    {
        if (!monthDays.TryGetValue(snapshot.Cutoff, out var monthDayAtCutoff))
        {
            if (snapshot.ReportDay == 1 && monthDays.Count == 0)
            {
                return [];
            }

            throw new InvalidDataException("The snapshot cutoff is absent from the pinned calendar.");
        }

        var assessments = ObserveKpi(definition, run, snapshot.Cutoff, monthDayAtCutoff, holidays,
                organization, workflows)
            .ToDictionary(assessment => assessment.Key, StringComparer.Ordinal);
        var recoveredDates = snapshot.ReportIssues
            .Where(issue => issue.Type == "late_arrival"
                && definition.Dependencies.Contains(issue.Source)
                && issue.EffectiveDate < snapshot.Cutoff)
            .Select(issue => issue.EffectiveDate!.Value)
            .Distinct()
            .OrderDescending();

        foreach (var day in recoveredDates)
        {
            if (!monthDays.TryGetValue(day, out var monthDay))
            {
                continue;
            }

            // A recovered point can surface on this morning even when today's value is healthy.
            // Today's adverse measurement takes precedence; historic measurements keep their actual date.
            foreach (var late in ObserveKpi(definition, run, day, monthDay, holidays, organization, []))
            {
                if (late.Condition is not null && assessments.GetValueOrDefault(late.Key)?.Condition is null)
                {
                    assessments[late.Key] = late;
                }
            }
        }

        return assessments.Values
            .OrderBy(assessment => assessment.Key, StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<SignalAssessment> ObserveKpi(KpiDefinition definition, KpiRun run,
        DateOnly day, int monthDay, IReadOnlySet<DateOnly> holidays, ReportOrganization organization,
        IReadOnlyList<WorkflowObservation> workflows)
    {
        var owner = organization.Owner(definition.EntityId);
        if (definition.Rule == "info" || owner is null)
        {
            return [];
        }

        var baselineRule = UsesWeekdayBaseline(definition);
        var points = run.Points.ToDictionary(p => (p.Date, p.Dimension));
        var dimensions = run.Points
            .Select(p => p.Dimension)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        var assessments = new List<SignalAssessment>();
        var workflowId = WorkflowFor(definition.KpiId);
        var evidence = workflows
            .Where(workflow => workflow.WorkflowId == workflowId && workflow.Slow)
            .Take(2)
            .ToArray();

        foreach (var dimension in dimensions)
        {
            var key = IntakeFingerprint.Of(new
            {
                definition.KpiId,
                dimension
            });
            if (!points.TryGetValue((day, dimension), out var point)
                || point.Value is not { } value
                || point.Status != "available"
                || (baselineRule && holidays.Contains(day))
                || (definition.Rule == "threshold_from_day8" && monthDay < 8))
            {
                assessments.Add(new(key, null, false));
                continue;
            }

            var measurement = baselineRule
                ? MeasureWeekdayDeviation(definition, points, day, dimension, value, holidays)
                : MeasureThresholdDeviation(definition, value);

            if (measurement is null)
            {
                assessments.Add(new(key, null, false));
                continue;
            }

            var kind = baselineRule
                ? "abnormal_trend"
                : ClassifyThreshold(definition.KpiId);
            var condition = measurement.Value.Severity is { } level
                ? new SignalCondition(key, definition.KpiId, dimension, kind, definition.EntityId, owner,
                    definition.Direction, value, measurement.Value.Deviation, level, definition.EscalateAfterDays,
                    workflowId is not null || definition.EntityId == "ORG", measurement.Value.Population,
                    evidence.Length == 1 ? evidence[0].Id : null, new(run.QueryId, null, null, day))
                : null;

            assessments.Add(new(key, condition, true));
        }

        return assessments;
    }

    public static IEnumerable<SignalAssessment> ObserveWorkflow(IEnumerable<WorkflowObservation> workflows,
        IReadOnlyDictionary<string, KpiDefinition> definitions, IReadOnlySet<string> executiveCauses)
    {
        foreach (var workflow in workflows)
        {
            var definition = definitions[workflow.OwnerKpiId];
            yield return ObserveStage("workflow_slowdown", workflow.MedianHours, workflow.Slow,
                workflow.TargetMedianHours, workflow.Completed);
            yield return ObserveStage("backlog", workflow.Overdue, workflow.HasOverdue,
                null, workflow.Backlog);

            SignalAssessment ObserveStage(string kind, decimal? value, bool breached, decimal? target, int? population)
            {
                var key = IntakeFingerprint.Of(new
                {
                    workflow.WorkflowId,
                    workflow.Stage,
                    kind
                });
                return new(key, breached && value is { } actual
                    ? new SignalCondition(key, definition.KpiId, null, kind, workflow.ScopeId, workflow.OwnerId, -1, actual,
                        target is { } baseline ? Percentage(actual - baseline, baseline) ?? 0 : 0,
                        SignalSeverity.Warning, definition.EscalateAfterDays, executiveCauses.Contains(workflow.Id),
                        population, workflow.Id, new(null, workflow.Id, null))
                    : null, value is not null);
            }
        }
    }

    public static SignalDay Advance(
        string snapshotId,
        int reportDay,
        ReportOrganization organization,
        IEnumerable<SignalAssessment> assessments,
        IReadOnlyList<SignalEpisode> prior)
    {
        var all = assessments.ToDictionary(assessment => assessment.Key, StringComparer.Ordinal);
        var previous = prior.ToDictionary(episode => episode.Key, StringComparer.Ordinal);
        var keys = all.Keys
            .Union(previous.Keys)
            .Order(StringComparer.Ordinal);
        var episodes = new List<SignalEpisode>();
        var occurrences = new List<SignalOccurrence>();
        var recipients = new List<SignalRecipientView>();
        var escalations = new List<SignalEscalation>();
        var suppressions = new List<SignalSuppression>();

        foreach (var key in keys)
        {
            var assessment = all.GetValueOrDefault(key);
            var before = previous.GetValueOrDefault(key);
            if (assessment?.Condition is not { } condition)
            {
                if (assessment?.Observed != true && before is not null)
                {
                    episodes.Add(before);
                }

                continue;
            }

            var update = UpdateEpisode(snapshotId, key, reportDay, organization, condition, before);
            episodes.Add(update.Episode);
            occurrences.Add(update.Occurrence);

            foreach (var (view, reasons) in GetRecipientViews(organization.Executive, update, before is null))
            {
                recipients.Add(view);
                if (view.Status == SignalStatus.Escalated)
                {
                    escalations.Add(new(view.EpisodeId, view.ManagerId, reasons));
                }

                if (view.Status == SignalStatus.Ongoing && update.SuppressUnchanged)
                {
                    suppressions.Add(new(view.EpisodeId, view.ManagerId, "unchanged"));
                }
            }
        }

        return new(episodes, occurrences, recipients, escalations, suppressions);
    }

    private static bool UsesWeekdayBaseline(KpiDefinition definition)
    {
        var baselineRule = definition.Rule.StartsWith("dow_baseline:", StringComparison.Ordinal);
        var threshold = definition.Rule is "threshold" or "threshold_from_day8";

        if (!baselineRule && !threshold)
        {
            throw new InvalidDataException($"Unregistered KPI signal rule {definition.Rule}.");
        }

        if (threshold && (definition.Warn is null || definition.Crit is null))
        {
            throw new InvalidDataException($"Signal thresholds are missing for {definition.KpiId}.");
        }

        return baselineRule;
    }

    private static KpiMeasurement? MeasureWeekdayDeviation(
        KpiDefinition definition,
        IReadOnlyDictionary<(DateOnly Date, string? Dimension), KpiPoint> points,
        DateOnly day,
        string? dimension,
        decimal value,
        IReadOnlySet<DateOnly> holidays)
    {
        var (baseline, population) = WeekdayBaseline(points, day, dimension, holidays);
        if (baseline is null) return null;
        if (baseline == 0)
        {
            return null;
        }

        var deviation = 100 * definition.Direction * (baseline.Value - value) / Math.Abs(baseline.Value);
        var limit = decimal.Parse(definition.Rule["dow_baseline:".Length..], CultureInfo.InvariantCulture);

        return new(deviation > limit ? SignalSeverity.Warning : null, deviation, population);
    }

    private static (decimal? Baseline, int Population) WeekdayBaseline(
        IReadOnlyDictionary<(DateOnly Date, string? Dimension), KpiPoint> points, DateOnly day,
        string? dimension, IReadOnlySet<DateOnly> holidays)
    {
        var comparable = Enumerable.Range(1, 4)
            .Where(week => day.DayNumber >= 7 * week)
            .Select(week => day.AddDays(-7 * week))
            .Where(date => !holidays.Contains(date))
            .Select(date => points.GetValueOrDefault((date, dimension)))
            .Where(point => point is { Status: "available", Value: not null })
            .Select(point => point!.Value!.Value).ToList();
        return (comparable.Count == 0 ? null : WorkflowReconstruction.Median(comparable), comparable.Count);
    }

    // Same pinned calendar and signal rules as the report; no browser-side calculation.
    internal static (decimal? Baseline, string? Status) DashboardAssessment(KpiDefinition definition,
        KpiRun run, ProjectionData projection)
    {
        if (definition.Rule == "info" || !projection.MonthStarts.TryGetValue(projection.Snapshot.Cutoff, out var monthDay))
            return (null, null);
        var day = projection.Snapshot.Cutoff;
        var points = run.Points.ToDictionary(p => (p.Date, p.Dimension));
        var baselineRule = UsesWeekdayBaseline(definition);
        var baseline = baselineRule ? WeekdayBaseline(points, day, null, projection.OfficialHolidays).Baseline : null;
        if (!points.TryGetValue((day, null), out var point) || point.Value is not { } value ||
            point.Status != "available" || (baselineRule && projection.OfficialHolidays.Contains(day)) ||
            (definition.Rule == "threshold_from_day8" && monthDay < 8))
            return (baseline, null);
        var measured = baselineRule ? MeasureWeekdayDeviation(definition, points, day, null, value, projection.OfficialHolidays)
            : MeasureThresholdDeviation(definition, value);
        return (baseline, measured is null ? null : measured.Value.Severity switch
        {
            SignalSeverity.Warning => "warning", SignalSeverity.Critical => "critical", _ => "normal"
        });
    }

    private static KpiMeasurement MeasureThresholdDeviation(KpiDefinition definition, decimal value)
    {
        var warn = definition.Warn!.Value;
        SignalSeverity? severity = null;

        if (definition.Direction * (value - definition.Crit!.Value) <= 0)
        {
            severity = SignalSeverity.Critical;
        }
        else if (definition.Direction * (value - warn) <= 0)
        {
            severity = SignalSeverity.Warning;
        }

        var target = definition.Target ?? warn;
        var deviation = Percentage(definition.Direction * (target - value), target) ?? 0;

        return new(severity, deviation, null);
    }

    private readonly record struct KpiMeasurement(SignalSeverity? Severity, decimal Deviation, int? Population);

    private static EpisodeUpdate UpdateEpisode(
        string snapshotId,
        string key,
        int reportDay,
        ReportOrganization organization,
        SignalCondition condition,
        SignalEpisode? before)
    {
        var elapsed = (before?.WarningDays ?? 0) + 1;
        var firstValue = before?.FirstValue ?? condition.Value;
        var lastValue = before?.LastValue ?? condition.Value;
        var history = before?.EscalationHistory ?? EscalationReason.None;
        var change = Percentage(Math.Abs(lastValue - condition.Value), lastValue)
            ?? (lastValue != condition.Value ? 100 : 0);
        var ownerChanged = before is not null && before.OwnerId != condition.OwnerId;
        var parent = organization.ParentManager(condition.ScopeId);
        if (parent is null && condition.ScopeId == "ORG")
        {
            parent = organization.Executive;
        }

        var parentReasons = parent is not null
            ? GetParentEscalationReasons(condition, before, elapsed, firstValue, history)
            : EscalationReason.None;
        var executiveReason = condition.ExecutiveWarning
            && !history.HasFlag(EscalationReason.WorkflowOrOrganization)
                ? EscalationReason.WorkflowOrOrganization
                : EscalationReason.None;

        if (ownerChanged)
        {
            if (parent is not null)
            {
                parentReasons |= history & ~EscalationReason.WorkflowOrOrganization;
            }

            executiveReason |= history & EscalationReason.WorkflowOrOrganization;
        }

        // Ownership changes update the current occurrence and retain the existing episode identity.
        var id = before?.Id ?? IntakeFingerprint.Of(new
        {
            snapshotId,
            key
        });
        var episode = new SignalEpisode(id, key, condition.OwnerId, condition.ScopeId, before?.OpenedDay ?? reportDay,
            firstValue, condition.Value, condition.Severity, elapsed, history | parentReasons | executiveReason,
            reportDay);
        var occurrenceCondition = parentReasons.HasFlag(EscalationReason.Deterioration)
            && (condition.Kind is "abnormal_trend" or "target_deviation")
                ? condition with
                {
                    Kind = "sudden_change"
                }
                : condition;
        var occurrence = new SignalOccurrence(id, occurrenceCondition);

        return new(episode, occurrence, parent, parentReasons, executiveReason, change < 10 && !ownerChanged);
    }

    private static EscalationReason GetParentEscalationReasons(
        SignalCondition condition,
        SignalEpisode? before,
        int elapsed,
        decimal firstValue,
        EscalationReason history)
    {
        var reasons = EscalationReason.None;
        if (condition.Severity == SignalSeverity.Critical && before?.Severity != SignalSeverity.Critical)
        {
            reasons |= EscalationReason.Critical;
        }

        if (elapsed > condition.EscalateAfterDays && !history.HasFlag(EscalationReason.WarningDuration))
        {
            reasons |= EscalationReason.WarningDuration;
        }

        var worsening = before is not null
            ? Percentage(condition.Direction * (firstValue - condition.Value), firstValue)
            : null;
        if (worsening >= 20 && !history.HasFlag(EscalationReason.Deterioration))
        {
            reasons |= EscalationReason.Deterioration;
        }

        return reasons;
    }

    private static IEnumerable<(SignalRecipientView View, EscalationReason Reasons)> GetRecipientViews(
        string executive,
        EpisodeUpdate update,
        bool newEpisode)
    {
        var episode = update.Episode;
        var audience = new Dictionary<string, EscalationReason>(StringComparer.Ordinal)
        {
            [episode.OwnerId] = EscalationReason.None
        };
        if (update.Parent is not null
            && (episode.EscalationHistory & ~EscalationReason.WorkflowOrOrganization) != EscalationReason.None)
        {
            audience[update.Parent] = update.ParentReasons;
        }

        if (episode.EscalationHistory.HasFlag(EscalationReason.WorkflowOrOrganization))
        {
            audience[executive] = audience.GetValueOrDefault(executive) | update.ExecutiveReason;
        }

        foreach (var (manager, reasons) in audience.OrderBy(recipient => recipient.Key, StringComparer.Ordinal))
        {
            var status = SignalStatus.Ongoing;
            if (reasons != EscalationReason.None)
            {
                status = SignalStatus.Escalated;
            }
            else if (newEpisode && manager == episode.OwnerId)
            {
                status = SignalStatus.New;
            }

            yield return (new SignalRecipientView(episode.Id, manager, status), reasons);
        }
    }

    private sealed record EpisodeUpdate(
        SignalEpisode Episode,
        SignalOccurrence Occurrence,
        string? Parent,
        EscalationReason ParentReasons,
        EscalationReason ExecutiveReason,
        bool SuppressUnchanged);

    private static decimal? Percentage(decimal difference, decimal reference) =>
        reference == 0 ? null : 100 * difference / Math.Abs(reference);

    private static string? WorkflowFor(string kpiId) => kpiId switch
    {
        "K_WF1_SLA" => "WF1",
        "K_WF2_SLA" => "WF2",
        "K_WF3_SLA_7D" => "WF3",
        _ => null
    };

    private static string ClassifyThreshold(string kpiId) => kpiId switch
    {
        "K_ORG_REV_MTD_ATTAIN" => "monthly_target_risk",
        var id when id.Contains("BACKLOG", StringComparison.Ordinal) => "backlog",
        var id when WorkflowFor(id) is not null => "workflow_slowdown",
        _ => "target_deviation"
    };
}
