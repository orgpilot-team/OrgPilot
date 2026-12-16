using System.Globalization;
using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record HomeSignalSource(DateOnly Cutoff, JsonElement Candidate, JsonElement Evidence);
internal sealed record HomeSignalCounts(int Total, int New, int Ongoing, int Escalated);
internal sealed record HomeSignalEvidence(string? QueryId, string? WorkflowObservationId, string? FollowUpId,
    string? EscalationRef);
internal sealed record HomeSignalMember(string EpisodeId, string ScopeId, string OwnerId, string Kind, string? KpiId,
    string? DefinitionId, string? Title, string Severity, string? Reading, string? Unit, DateOnly? ObservedOn,
    bool Suppressed, HomeSignalEvidence Evidence);
internal sealed record HomeSignalItem(string Id, string RecipientId, string Lifecycle, string Severity, int Rank,
    int? PriorityPosition, string? ScopeId, string? OwnerId, string? Title, string? Reading, string? Unit,
    string? Explanation, DateOnly? ObservedOn, IReadOnlyList<HomeSignalMember> Members);
internal sealed record HomeSignalsResponse(EvidenceSnapshot Snapshot, string ScopeId, string RecipientId, DateOnly? Cutoff,
    string Availability, string Coverage, HomeSignalCounts? Counts, IReadOnlyList<HomeSignalItem> Items);

internal static class HomeSignalProjection
{
    private sealed record RankedItem(string Id, string Status, string[] EpisodeIds);
    private sealed record SignalNumber(string QueryId, string KpiId, string DefinitionId, string Name, string Unit,
        string? Dimension);
    private sealed record SourceEvidence(string? QueryId, string? WorkflowObservationId, string? FollowUpId,
        DateOnly? ObservedOn);
    private sealed record SourceCondition(string ScopeId, string OwnerId, string Kind, string? KpiId, string? Dimension,
        int Severity, decimal Value, SourceEvidence Evidence);
    private sealed record Occurrence(string EpisodeId, SourceCondition Condition);
    private sealed record SignalContext(string EpisodeId, bool NarrativeEligible, string? EscalationRef);
    private sealed record RecipientContext(string[] PriorityKpiIds, SignalContext[] Signals);

    internal static HomeSignalsResponse Project(EvidenceSnapshot snapshot, string scope, string recipient,
        IReadOnlySet<string> allowedScopes, DateOnly? cutoff, HomeSignalSource? source, int limit, bool retainedOnly = false)
    {
        if (source is null || source.Cutoff != cutoff ||
            source.Evidence.GetProperty("RecipientContext").Deserialize<RecipientContext>() is not { } context)
        {
            return new(snapshot, scope, recipient, cutoff, "unavailable", "unavailable", null, []);
        }

        var occurrences = source.Evidence.GetProperty("Signals").Deserialize<Occurrence[]>()!
            .ToDictionary(item => item.EpisodeId, StringComparer.Ordinal);
        var signalContext = context.Signals.ToDictionary(item => item.EpisodeId, StringComparer.Ordinal);
        var numbers = source.Candidate.GetProperty("Numbers").Deserialize<SignalNumber[]>()!
            .ToLookup(item => (item.QueryId, item.KpiId, item.Dimension));
        var priorities = context.PriorityKpiIds.Select((id, index) => (id, index))
            .ToDictionary(item => item.id, item => item.index + 1, StringComparer.Ordinal);
        var items = new List<HomeSignalItem>();
        var ranked = source.Candidate.GetProperty("Items").Deserialize<RankedItem[]>()!
            .Concat(source.Candidate.GetProperty("OpenItems").Deserialize<RankedItem[]>()!);
        if (retainedOnly) ranked = source.Candidate.GetProperty("OpenItems").Deserialize<RankedItem[]>()!;
        foreach (var item in ranked)
        {
            var members = item.EpisodeIds.Select(ReadMember).OfType<HomeSignalMember>().ToArray();
            if (members.Length != item.EpisodeIds.Length || members.All(member => member.Suppressed) != retainedOnly)
            {
                continue;
            }

            var single = members.Length == 1 ? members[0] : null;
            var position = members.Select(member =>
                priorities.TryGetValue(member.KpiId ?? "", out var value) ? (int?)value : null).Min();
            items.Add(new(item.Id, recipient, item.Status,
                members.Any(member => (retainedOnly || !member.Suppressed) && member.Severity == "critical") ? "critical" : "warning",
                items.Count + 1, position, Common(members.Select(member => member.ScopeId)),
                Common(members.Select(member => member.OwnerId)), Common(members.Select(member => member.Title)),
                single?.Reading, single?.Unit, null, single?.ObservedOn, members));
        }

        var counts = new HomeSignalCounts(items.Count, items.Count(item => item.Lifecycle == "new"),
            items.Count(item => item.Lifecycle == "ongoing"), items.Count(item => item.Lifecycle == "escalated"));
        return new(snapshot, scope, recipient, cutoff, "available", items.Count > limit ? "bounded" : "complete",
            counts, items.Take(limit).ToArray());

        HomeSignalMember? ReadMember(string episode)
        {
            if (!occurrences.TryGetValue(episode, out var occurrence) || !signalContext.TryGetValue(episode, out var signal))
            {
                return null;
            }
            var condition = occurrence.Condition;
            var evidence = condition.Evidence;
            if (!allowedScopes.Contains(condition.ScopeId) || evidence.ObservedOn > cutoff ||
                condition.Severity is not (1 or 2))
            {
                return null;
            }
            var number = numbers[(evidence.QueryId ?? "", condition.KpiId ?? "", condition.Dimension)].SingleOrDefault();
            var stage = evidence.WorkflowObservationId is not null && condition.Kind is "workflow_slowdown" or "backlog";
            var backlog = condition.Kind == "backlog";
            return new(episode, condition.ScopeId, condition.OwnerId, condition.Kind, condition.KpiId,
                number?.DefinitionId, stage ? (backlog ? "موارد معوق در مرحلهٔ گردش کار" : "کندی مرحلهٔ گردش کار") :
                    number?.Name ?? condition.KpiId, condition.Severity == 2 ? "critical" : "warning",
                !stage && evidence.ObservedOn is null ? null : condition.Value.ToString(CultureInfo.InvariantCulture),
                stage ? (backlog ? "مورد" : "ساعت") : number?.Unit,
                evidence.ObservedOn, !signal.NarrativeEligible,
                new(evidence.QueryId, evidence.WorkflowObservationId, evidence.FollowUpId, signal.EscalationRef));
        }
    }

    private static string? Common(IEnumerable<string?> values)
    {
        var distinct = values.Distinct(StringComparer.Ordinal).Take(2).ToArray();
        return distinct.Length == 1 ? distinct[0] : null;
    }
}
