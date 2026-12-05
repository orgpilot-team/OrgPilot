using System.Text.Json.Serialization;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Signals;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Modules.Reporting;

public sealed record ApprovedGuardrail(string KpiId, string QueryId, DateOnly ObservedOn, decimal Value, decimal Limit,
    bool Breached);
public sealed record ApprovedFollowUpFact(string Id, string ScopeId, string DecisionId, string? QueryId,
    string KpiId, string AssessmentStatus, ApprovedGuardrail? Guardrail = null,
    string? TargetScopeId = null, string? ExecutionRef = null);
public sealed record DataQualityNote(string Source, string Code);

public sealed record ReportScope(string ManagerId, string EntityId, string OrganizationVersion);
public sealed record ReportNumber(string KpiId, string Name, string QueryId, string DefinitionId,
    string Unit, int? Precision, string? Dimension, decimal? Value, string Status);

public sealed record ReportEvidencePackage(string Id, string SnapshotId, ReportScope Scope, PinnedVersions Versions,
    IReadOnlyList<string> BatchIds, IReadOnlyList<string> QueryIds, IReadOnlyList<string> WorkflowObservationIds,
    IReadOnlyList<SignalOccurrence> Signals, IReadOnlyList<ApprovedFollowUpFact> FollowUps, IReadOnlyList<DataQualityNote> Notes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HistoricalDecision>? DecisionHistory = null);

public sealed record CanonicalReport(string Id, string EvidenceId, int ReportDay, DateOnly DataThrough, ReportScope Scope,
    IReadOnlyList<ReportSignalItem> Items, IReadOnlyList<ReportSignalItem> OpenItems,
    IReadOnlyList<ReportNumber> Numbers, IReadOnlyList<IntakeIssue> DataIssues);

public sealed record InternalReport(CanonicalReport Candidate, ReportEvidencePackage Evidence);

public static class ReportEvidenceAssembler
{
    private const int ItemLimit = 5;

    public static IReadOnlyList<InternalReport> Assemble(
        string resultId,
        DailySnapshot snapshot,
        ReportOrganization organization,
        IReadOnlyList<ManagerPriority> priorities,
        IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs,
        IReadOnlyList<WorkflowObservation> workflows,
        SignalDay signals,
        IReadOnlyList<ApprovedFollowUpFact> followUps,
        bool firstInChain = false, IReadOnlyList<HistoricalDecision>? decisionHistory = null)
    {
        var ranking = SignalRanking.ForReport(signals, organization, priorities, definitions);
        var results = new List<InternalReport>(organization.Managers.Count);

        foreach (var manager in organization.Managers)
        {
            var isExecutive = manager.Id == organization.Executive;
            var ranked = ranking[manager.Id];
            var selected = ranked.Items
                .Where(item => !item.Suppressed)
                .Take(ItemLimit)
                .Select(item => item.Item)
                .ToArray();
            var selectedIds = selected
                .Select(item => item.Id)
                .ToHashSet(StringComparer.Ordinal);
            var open = ranked.Items
                .Where(item => !selectedIds.Contains(item.Item.Id))
                .Select(item => item.Item)
                .ToArray();

            var visibleRuns = runs
                .Where(run => organization.Covers(manager.ScopeId, definitions[run.KpiId].EntityId))
                .OrderBy(run => run.KpiId, StringComparer.Ordinal)
                .ToArray();
            var numbers = ReadReportNumbers(visibleRuns, definitions, snapshot.Cutoff).ToArray();
            var visibleWorkflows = workflows
                .Where(workflow => organization.Covers(manager.ScopeId, workflow.ScopeId))
                .ToArray();
            var visibleFollowUps = followUps
                .Where(followUp => organization.Covers(manager.ScopeId, followUp.ScopeId) &&
                    organization.Covers(manager.ScopeId, followUp.TargetScopeId ?? followUp.ScopeId))
                .OrderBy(followUp => followUp.Id, StringComparer.Ordinal)
                .ToArray();
            var visibleHistory = decisionHistory?
                .Where(decision => decision.DecidedOn <= snapshot.Cutoff && organization.Covers(manager.ScopeId, decision.ScopeId))
                .ToArray();
            var deps = visibleRuns
                .SelectMany(run => definitions[run.KpiId].Dependencies)
                .ToHashSet(StringComparer.Ordinal);
            var issues = snapshot.ReportIssues
                .Where(issue => isExecutive || deps.Contains(issue.Source))
                .ToArray();
            DataQualityNote[] notes = firstInChain && (isExecutive || deps.Contains("crm_lead_events"))
                ? [new("crm_lead_events", "rejection_event_not_recorded")]
                : [];

            var scope = new ReportScope(manager.Id, manager.ScopeId, snapshot.Versions.Organization);
            var queryIds = visibleRuns
                .Select(run => run.QueryId)
                .Concat(visibleFollowUps.SelectMany(followUp => followUp.Guardrail is { } guardrail
                    ? new[] { followUp.QueryId, guardrail.QueryId }
                    : [followUp.QueryId]).OfType<string>())
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            var evidenceId = IntakeFingerprint.Of(new
            {
                resultId,
                manager.Id,
                Type = "evidence"
            });
            var evidence = new ReportEvidencePackage(evidenceId, snapshot.Id, scope, snapshot.Versions,
                snapshot.BatchIds, queryIds, visibleWorkflows.Select(workflow => workflow.Id).ToArray(),
                ranked.Occurrences, visibleFollowUps, notes, visibleHistory is { Length: > 0 } ? visibleHistory : null);
            var reportId = IntakeFingerprint.Of(new
            {
                resultId,
                manager.Id,
                Type = "report"
            });
            var report = new CanonicalReport(reportId,
                evidence.Id, snapshot.ReportDay, snapshot.Cutoff, scope, selected, open, numbers, issues);

            results.Add(new(report, evidence));
        }

        return results;
    }

    private static IEnumerable<ReportNumber> ReadReportNumbers(
        IEnumerable<KpiRun> runs,
        IReadOnlyDictionary<string, KpiDefinition> definitions,
        DateOnly cutoff)
    {
        foreach (var run in runs)
        {
            var definition = definitions[run.KpiId];
            var points = run.Points
                .Where(point => point.Date == cutoff)
                .OrderBy(point => point.Dimension, StringComparer.Ordinal)
                .ToArray();
            if (points.Length == 0)
            {
                points = [new(cutoff, null, null, "no_population")];
            }

            foreach (var point in points)
            {
                yield return new(run.KpiId, definition.Name, run.QueryId, run.DefinitionId, run.Unit,
                    run.Precision, point.Dimension, point.Value, point.Status);
            }
        }
    }
}
