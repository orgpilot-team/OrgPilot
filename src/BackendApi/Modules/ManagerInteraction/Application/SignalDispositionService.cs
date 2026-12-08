using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record SignalDispositionRequest(string? ReportId, string? EpisodeId, Guid CommandId,
    string? RecipientId);

internal sealed class SignalDispositionService(PostgreSqlScopedQuery query, ReportEvidenceService evidence,
    PostgreSqlSignalDispositionStore store, AccessPolicy policy)
{
    internal async Task ApplyAsync(DecisionActor actor, SignalDispositionRequest request,
        SignalDispositionAction action, CancellationToken cancellationToken)
    {
        if (!DecisionFollowUpPolicy.HasText(request.ReportId, 200) ||
            !DecisionFollowUpPolicy.HasText(request.EpisodeId, 500))
        {
            throw new InvalidOperationException("A disposition requires a report and episode reference.");
        }

        var roots = actor.Organization.Units.Where(unit => unit.ParentId is null).ToArray();
        if (roots.Length != 1 || roots[0].Id != actor.ScopeId || roots[0].ManagerId != actor.Id ||
            !DecisionFollowUpPolicy.HasAssignment(actor.Organization, actor.Id, actor.ScopeId))
        {
            throw new UnauthorizedAccessException();
        }

        var projection = await query.ReadLatestProjectionAsync(cancellationToken);
        if (projection is null || projection.Snapshot.OrganizationVersion != actor.OrganizationVersion)
        {
            throw new UnauthorizedAccessException();
        }

        var read = await evidence.ReadForActorAsync(new(actor.Id), projection.Snapshot, actor.ScopeId,
            request.ReportId!, null, cancellationToken, includeCanonical: true);
        if (read.Canonical is not { } canonical || read.Evidence is null ||
            ResolveScope(canonical, request.EpisodeId!) is not { } scope)
        {
            throw new UnauthorizedAccessException();
        }

        if (action == SignalDispositionAction.Refer && request.RecipientId is { } recipient &&
            policy.Authorize(new(recipient), projection,
                new(EvidenceResource.Metrics, EvidencePurpose.MonitorPerformance, scope)) is null)
        {
            throw new UnauthorizedAccessException();
        }

        var record = SignalDispositionPolicy.Authorize(actor, request.EpisodeId!, scope,
            new(request.CommandId, action, request.RecipientId));
        await store.AppendAsync(record, cancellationToken);
    }

    internal static string? ResolveScope(AgentCanonicalSource canonical, string episodeId)
    {
        if (!canonical.Report.Candidate.TryGetProperty("Items", out var items) ||
            items.ValueKind != JsonValueKind.Array ||
            !items.EnumerateArray().Any(item => item.TryGetProperty("EpisodeIds", out var ids) &&
                ids.ValueKind == JsonValueKind.Array && ids.EnumerateArray().Any(id => id.GetString() == episodeId)) ||
            !canonical.Report.Evidence.TryGetProperty("Signals", out var signals) ||
            signals.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var matches = signals.EnumerateArray().Where(signal =>
            signal.TryGetProperty("EpisodeId", out var id) && id.GetString() == episodeId).ToArray();
        if (matches.Length != 1 || !matches[0].TryGetProperty("Condition", out var condition) ||
            !condition.TryGetProperty("ScopeId", out var scope) || scope.GetString() is not { } scopeId ||
            !canonical.VisibleScopeIds.Contains(scopeId))
        {
            return null;
        }

        return scopeId;
    }
}
