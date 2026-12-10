using OrgPilot.BackgroundWorker.Modules.DecisionEffects;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Signals;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.BackgroundWorker.Modules.Reporting;

public sealed record DailyAnalyticsState(string Id, int ReportDay, DateOnly Cutoff, IReadOnlyList<SignalEpisode> Episodes);

public sealed record DailyAnalyticsResult(string Id, string SnapshotId, string? PredecessorId, string PolicyVersion, int ReportDay,
    DateOnly Cutoff, IReadOnlyList<WorkflowObservation> Workflows, SignalDay Signals, IReadOnlyList<InternalReport> Reports);

/// <summary>Builds and persists workflow observations, signal state, and internal report evidence for a pinned snapshot.</summary>
public sealed class DailyAnalyticsProcessor(DailyKpiProcessor kpiProcessor, IKpiRegistry registry,
    PinnedWorkflowInputsReader inputReader, IDailyAnalyticsRunStore store, IScopedEvidenceProjectionStore evidence,
    DecisionEffectRun effects, DecisionHistoryReader decisionHistory, ChartPolicy chartPolicy)
{
    private const string EngineVersion = "workflow-signals-report-evidence-v3";

    /// <summary>Reopens a stored snapshot and calculates its pinned KPIs before building daily analytics.</summary>
    /// <param name="snapshotId">The stored snapshot to reopen.</param>
    /// <param name="predecessorId">The prior day's result ID, or <see langword="null"/> to start a chain.</param>
    /// <param name="cancellationToken">The token that cancels snapshot replay and analytics processing.</param>
    public async Task<DailyAnalyticsResult> RunAsync(
        string snapshotId,
        string? predecessorId,
        CancellationToken cancellationToken = default)
    {
        var projection = await kpiProcessor.ReloadAsync(snapshotId, cancellationToken);
        var runs = await kpiProcessor.CalculateAsync(projection, cancellationToken);

        return await BuildCoreAsync(projection, runs, predecessorId, [], true, cancellationToken);
    }

    /// <summary>Reconstructs only the aggregate Workflow projection for an existing scoped snapshot.</summary>
    /// <remarks>No report, signal, snapshot, replay receipt, or publication state is rebuilt or promoted.
    /// The existing scoped projection foreign key and immutable content hash remain mandatory.</remarks>
    public async Task<bool> RebuildWorkflowControlAsync(string snapshotId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotId);
        var projection = await kpiProcessor.ReloadAsync(snapshotId, cancellationToken);
        var runs = await registry.ReadRunsAsync(snapshotId, cancellationToken);
        var definitions = await ReadPinnedDefinitionsAsync(projection,
            runs.ToDictionary(run => run.KpiId, StringComparer.Ordinal), cancellationToken);
        var input = await inputReader.ReadAsync(projection.Snapshot, definitions, cancellationToken);
        return await evidence.SaveWorkflowControlAsync(projection, definitions, runs, input.Stages,
            input.Organization.Revision, cancellationToken);
    }

    /// <summary>Builds daily analytics from KPI results already calculated for the pinned snapshot.</summary>
    /// <exception cref="InvalidDataException">The KPI inputs or preceding result do not match the snapshot.</exception>
    public Task<DailyAnalyticsResult> BuildAsync(
        ProjectionData projection,
        IReadOnlyList<KpiRun> runs,
        string? predecessorId,
        IReadOnlyList<ApprovedFollowUpFact> followUps,
        CancellationToken cancellationToken = default) =>
        BuildCoreAsync(projection, runs, predecessorId, followUps, false, cancellationToken);

    internal Task<DailyAnalyticsResult> BuildReplayAsync(ProjectionData projection,IReadOnlyList<KpiRun> runs,
        string? predecessorId,string replayId,CancellationToken token) =>
        BuildCoreAsync(projection,runs,predecessorId,[],true,token,replayId);

    private async Task<DailyAnalyticsResult> BuildCoreAsync(
        ProjectionData projection, IReadOnlyList<KpiRun> runs, string? predecessorId,
        IReadOnlyList<ApprovedFollowUpFact> followUps, bool readProductExecutions, CancellationToken cancellationToken,
        string? replayId = null)
    {
        var snapshot = projection.Snapshot;
        var byKpi = runs.ToDictionary(run => run.KpiId, StringComparer.Ordinal);
        var definitions = await ReadPinnedDefinitionsAsync(projection, byKpi, cancellationToken);
        var predecessor = await ReadPredecessorAsync(snapshot, predecessorId, cancellationToken);
        var input = await inputReader.ReadAsync(snapshot, definitions, cancellationToken);
        var historicalDecisions = await decisionHistory.ReadAsync(snapshot, input.Organization, cancellationToken);
        var workflows = WorkflowReconstruction.Rebuild(snapshot, input.Stages, cancellationToken);
        // Evaluation replay supplies its own frozen follow-ups. The product
        // analytics entry point reads actual execution records as of the cutoff.
        var approvedEffects = readProductExecutions
            ? await effects.EvaluateAsync(projection, runs, definitions, input.Organization, cancellationToken,replayId)
            : followUps;
        var orderedFollowUps = approvedEffects
            .OrderBy(fact => fact.Id, StringComparer.Ordinal)
            .ToArray();
        var signals = EvaluateSignals(projection, byKpi, definitions, workflows, input.Organization,
            orderedFollowUps, predecessor);

        var policy = IntakeFingerprint.Of(new
        {
            EngineVersion,
            snapshot.Versions.Policy
        });
        var id = IntakeFingerprint.Of(new
        {
            snapshotId = snapshot.Id,
            predecessorId,
            policy,
            orderedFollowUps
        });
        var reports = ReportEvidenceAssembler.Assemble(id, snapshot, input.Organization, input.Priorities,
            definitions, runs, workflows, signals, orderedFollowUps, predecessor is null, historicalDecisions);
        var result = new DailyAnalyticsResult(id, snapshot.Id, predecessorId, policy, snapshot.ReportDay,
            snapshot.Cutoff, workflows, signals, reports);

        // Re-execute each report-bound registered query only once for this pinned
        // projection, not once per manager or per model-authored reference.
        var reportQueryIds = reports.SelectMany(report => report.Candidate.Numbers)
            .Select(number => number.QueryId).ToHashSet(StringComparer.Ordinal);
        await kpiProcessor.RecheckReportQueriesAsync(projection,
            runs.Where(run => reportQueryIds.Contains(run.QueryId)), cancellationToken);

        // Chart data is derived after pinned query verification. It is not included in the legacy
        // analytics fingerprint or canonical report JSON. Existing reports are never backfilled.
        var chartSets = reports.Select(report => ReportChartPolicy.Build(report, definitions, runs, chartPolicy)).ToArray();
        await store.SaveAsync(result, cancellationToken, chartSets);
        await evidence.SaveAsync(projection, definitions, runs, workflows, input.Organization.Revision, cancellationToken);
        await evidence.SaveWorkflowControlAsync(projection, definitions, runs, input.Stages,
            input.Organization.Revision, cancellationToken);

        return result;
    }

    private async Task<IReadOnlyDictionary<string, KpiDefinition>> ReadPinnedDefinitionsAsync(
        ProjectionData projection,
        IReadOnlyDictionary<string, KpiRun> byKpi,
        CancellationToken cancellationToken)
    {
        var snapshot = projection.Snapshot;
        var versions = snapshot.Versions.KpiVersions
            ?? throw new InvalidDataException("Snapshot has no pinned KPI versions.");

        var invalidInput = byKpi.Count != versions.Count
            || versions.Any(version =>
                !byKpi.TryGetValue(version.KpiId, out var run)
                || run.DefinitionId != version.DefinitionId
                || run.SnapshotId != snapshot.Id
                || run.ProjectionHash != projection.Hash
                || run.ResultHash != IntakeFingerprint.Of(run.Points));

        if (invalidInput)
        {
            throw new InvalidDataException("KPI results must be complete and match the pinned snapshot.");
        }

        var definitionIds = versions
            .Select(version => version.DefinitionId)
            .ToArray();
        var pinnedDefinitions = await registry.ReadManyAsync(definitionIds, cancellationToken);
        var definitions = pinnedDefinitions.ToDictionary(definition => definition.KpiId, StringComparer.Ordinal);

        if (versions.Any(version =>
            !definitions.TryGetValue(version.KpiId, out var definition) || definition.Id != version.DefinitionId))
        {
            throw new InvalidDataException("KPI identifiers and pinned definitions disagree.");
        }

        return definitions;
    }

    private async Task<DailyAnalyticsState?> ReadPredecessorAsync(
        DailySnapshot snapshot,
        string? predecessorId,
        CancellationToken cancellationToken)
    {
        if (predecessorId is null)
        {
            return null;
        }

        var predecessor = await store.ReadStateAsync(predecessorId, cancellationToken);

        if (predecessor.ReportDay != snapshot.ReportDay - 1 || predecessor.Cutoff != snapshot.Cutoff.AddDays(-1))
        {
            throw new InvalidDataException("The preceding analytics result must belong to the previous business day.");
        }

        return predecessor;
    }

    private static SignalDay EvaluateSignals(
        ProjectionData projection,
        IReadOnlyDictionary<string, KpiRun> byKpi,
        IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<WorkflowObservation> workflows,
        ReportOrganization organization,
        IReadOnlyList<ApprovedFollowUpFact> followUps,
        DailyAnalyticsState? predecessor)
    {
        var snapshot = projection.Snapshot;
        var kpiSignals = definitions.Values
            .SelectMany(definition => SignalEngine.ObserveReportKpi(
                definition,
                byKpi[definition.KpiId],
                snapshot,
                projection.MonthStarts,
                projection.OfficialHolidays,
                organization,
                workflows))
            .ToArray();
        var causes = kpiSignals
            .Where(signal => signal.Condition?.ExecutiveWarning == true)
            .Select(signal => signal.Condition!.CauseReference)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var assessments = kpiSignals
            .Concat(SignalEngine.ObserveWorkflow(workflows, definitions, causes))
            .Concat(ObserveGuardrails(followUps, organization, definitions, snapshot.Cutoff));

        return SignalEngine.Advance(snapshot.Id, snapshot.ReportDay, organization, assessments,
            predecessor?.Episodes ?? []);
    }

    private static IEnumerable<SignalAssessment> ObserveGuardrails(IReadOnlyList<ApprovedFollowUpFact> followUps,
        ReportOrganization organization, IReadOnlyDictionary<string, KpiDefinition> definitions, DateOnly cutoff)
    {
        foreach (var followUp in followUps)
        {
            if (followUp.Guardrail is not { } guardrail)
            {
                continue;
            }

            var owner = organization.Owner(followUp.ScopeId);
            if (guardrail.ObservedOn > cutoff
                || owner is null
                || !definitions.TryGetValue(guardrail.KpiId, out var definition)
                || !organization.Covers(followUp.ScopeId, definition.EntityId))
            {
                throw new InvalidDataException("Guardrail lacks an eligible scope, KPI, or pinned date.");
            }

            var key = IntakeFingerprint.Of(new
            {
                followUp.DecisionId,
                guardrail.KpiId,
                kind = "guardrail_breach"
            });
            if (!guardrail.Breached)
            {
                yield return new(key, null, true);
                continue;
            }

            var deviation = guardrail.Limit == 0
                ? 0
                : 100 * Math.Abs(guardrail.Value - guardrail.Limit) / Math.Abs(guardrail.Limit);
            var condition = new SignalCondition(key, guardrail.KpiId, null, "guardrail_breach", followUp.ScopeId,
                owner, definition.Direction, guardrail.Value, deviation, SignalSeverity.Warning,
                definition.EscalateAfterDays, false, null, null,
                new(guardrail.QueryId, null, followUp.Id, guardrail.ObservedOn));

            yield return new(key, condition, true);
        }
    }
}
