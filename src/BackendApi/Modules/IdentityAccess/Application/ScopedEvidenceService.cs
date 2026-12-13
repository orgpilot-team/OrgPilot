using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record EvidenceRead(Guid QueryId, string Outcome, IReadOnlyList<JsonElement> Rows)
{
    internal string? Reason { get; init; }
    internal CalendarWeekSelection? CalendarWeek { get; init; }
    internal MetricQuestionRead? MetricQuestion { get; init; }
}

internal sealed record CalendarWeekSelection(DateOnly From, DateOnly Through, DateOnly RequestedThrough)
{
    internal static DateOnly StartOfWeek(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 1) % 7));

    internal static CalendarWeekSelection At(DateOnly anchor, DateOnly cutoff) =>
        new(StartOfWeek(anchor), cutoff < anchor ? cutoff : anchor, anchor);
}

internal sealed record EvidenceReadReceipt(Guid QueryId, string ManagerId, EvidenceSnapshot Snapshot,
    EvidenceRequest Request, string Outcome, string ResultHash, string TraceId, string? QuestionId = null,
    string? ValidatedSql = null, string? AgentJobId = null, int? AgentAttemptNumber = null);

internal interface IScopedQueryPort
{
    Task<EvidenceProjection?> ReadProjectionAsync(string snapshotId, CancellationToken cancellationToken);
    Task<IReadOnlyList<JsonElement>> ReadAsync(EvidenceGrant grant, CancellationToken cancellationToken);
    Task RecordAsync(EvidenceReadReceipt receipt, CancellationToken cancellationToken);
    Task<IReadOnlyList<JsonElement>> ReadWorkflowControlAsync(EvidenceGrant grant, bool identityOnly,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JsonElement>>([]);
    Task<IReadOnlyList<JsonElement>> ReadDecisionEffectsAsync(EvidenceGrant grant, string? replayRunId,
        CancellationToken cancellationToken) => throw new NotSupportedException("Decision effect reads require the scoped PostgreSQL port.");
    Task<bool> HasCalendarWeekObservationsAsync(EvidenceGrant grant, CalendarWeekSelection week,
        CancellationToken cancellationToken) => throw new NotSupportedException("Calendar week reads require the scoped PostgreSQL port.");
}

internal sealed class ScopedEvidenceService(IManagerIdentityResolver identities, AccessPolicy policy, IScopedQueryPort query,
    AuditService auditService)
{
    internal async Task<EvidenceRead> ReadAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        EvidenceRequest request, CancellationToken cancellationToken) =>
        await ReadForActorAsync(await identities.ResolveAsync(login, cancellationToken), snapshot, request,
            cancellationToken);

    internal async Task<EvidenceRead> ReadForActorAsync(AuthenticatedManager? actor, EvidenceSnapshot snapshot,
        EvidenceRequest request, CancellationToken cancellationToken, AgentJobFence? fence = null, string? replayRunId = null,
        bool workflowControl = false, bool identityOnly = false, CalendarWeekSelection? calendarWeek = null,
        MetricQuestionRead? beyondCutoff = null)
    {
        if ((calendarWeek is not null || beyondCutoff is not null) && request is not
            { Resource: EvidenceResource.Metrics, Purpose: EvidencePurpose.MonitorPerformance, Measure: null })
        {
            throw new InvalidDataException("Question intervals require a scoped catalog-level metric read.");
        }
        using var audit = new Activity("evidence.read-receipt").SetIdFormat(ActivityIdFormat.W3C).Start();
        var id = Guid.NewGuid();
        var outcome = "refused_out_of_scope";
        var recordedScopeId = "";
        string? reason = null;
        IReadOnlyList<JsonElement> rows = [];
        if (actor is not null && snapshot.PolicyVersion == EvidenceProjectionVersion.Current)
        {
            var projection = await query.ReadProjectionAsync(snapshot.Id, cancellationToken);
            if (projection is null)
            {
                outcome = "data_unavailable";
            }
            else if (projection.Snapshot == snapshot)
            {
                if (projection.Organization.Units.Any(unit => unit.Id == request.ScopeId) ||
                    projection.Organization.Teams.Any(team => team.Id == request.ScopeId))
                {
                    recordedScopeId = request.ScopeId;
                }

                if (policy.Authorize(actor, projection, request) is { } grant)
                {
                    if (calendarWeek is not null)
                    {
                        // The current registry has day, rolling, MTD and history definitions. None
                        // supplies a target for this calendar week, even when observations exist.
                        var hasObservations = calendarWeek.From <= calendarWeek.Through &&
                            await query.HasCalendarWeekObservationsAsync(grant, calendarWeek, cancellationToken);
                        reason = hasObservations ? "calendar_week_target_unregistered" : "calendar_week_data_unavailable";
                    }
                    else if (beyondCutoff is null)
                    {
                        rows = request.Resource == EvidenceResource.DecisionEffects
                            ? await ReadDecisionEffectsAsync(actor, projection, request, replayRunId, cancellationToken)
                            : workflowControl && request.Resource == EvidenceResource.Workflow
                                ? await query.ReadWorkflowControlAsync(grant, identityOnly, cancellationToken)
                                : await query.ReadAsync(grant, cancellationToken);
                    }
                    outcome = rows.Count == 0 ? "data_unavailable" : "available";
                }
            }
        }

        var recordedRequest = request with
        {
            ScopeId = recordedScopeId,
            Measure = rows.Count > 0 ? workflowControl ? identityOnly ? "workflow-control-identity-v1" : "workflow-control-v1" : request.Measure : null
        };
        var hash = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
        await query.RecordAsync(new(id, actor?.Id ?? "", snapshot, recordedRequest, outcome, hash,
            audit.TraceId.ToHexString(), AgentJobId: fence?.JobId, AgentAttemptNumber: fence?.AttemptNumber),
            cancellationToken);
        await auditService.RecordAsync(new(AuditEventKind.EvidenceRead, actor?.Id ?? "", snapshot.Id,
            snapshot.OrganizationVersion, snapshot.PolicyVersion, ResourceName(request.Resource),
            PurposeName(request.Purpose), recordedRequest.ScopeId, outcome, hash, null, null, null,
            audit.TraceId.ToHexString(), null), cancellationToken);
        return new(id, outcome, rows) { Reason = reason, CalendarWeek = calendarWeek, MetricQuestion = beyondCutoff };
    }

    private async Task<IReadOnlyList<JsonElement>> ReadDecisionEffectsAsync(AuthenticatedManager actor,
        EvidenceProjection projection, EvidenceRequest request, string? replayRunId, CancellationToken token)
    {
        var visible = policy.DescribeDashboardAccess(actor, projection)?.VisibleScopes
            ?? throw new UnauthorizedAccessException();
        var parents = visible.ToDictionary(scope => scope.Id, scope => scope.ParentId, StringComparer.Ordinal);
        bool Included(string scope)
        {
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = scope;
            while (cursor is not null && visited.Add(cursor))
            {
                if (cursor == request.ScopeId) return true;
                cursor = parents.GetValueOrDefault(cursor);
            }
            return false;
        }

        var rows = new List<JsonElement>();
        foreach (var scope in visible.Where(scope => Included(scope.Id)))
        {
            if (policy.Authorize(actor, projection, request with { ScopeId = scope.Id }) is { } grant)
                rows.AddRange(await query.ReadDecisionEffectsAsync(grant, replayRunId, token));
            if (rows.Count > 256)
                throw new InvalidDataException("Decision effect read exceeds its bounded result size.");
        }
        return rows;
    }

    private static string ResourceName(EvidenceResource resource) => resource switch
    {
        EvidenceResource.Metrics => "metrics",
        EvidenceResource.Workflow => "workflow",
        EvidenceResource.Workload => "workload",
        EvidenceResource.WorkloadTotals => "workload-totals",
        EvidenceResource.SalesTarget => "sales-target",
        EvidenceResource.ReportPackage => "report-package",
        EvidenceResource.DecisionEffects => "decision-effects",
        _ => "unknown"
    };

    private static string PurposeName(EvidencePurpose purpose) => purpose switch
    {
        EvidencePurpose.MonitorPerformance => "monitor-performance",
        EvidencePurpose.MonitorWorkflows => "monitor-workflows",
        EvidencePurpose.ManageWorkload => "manage-workload",
        _ => "unknown"
    };
}
