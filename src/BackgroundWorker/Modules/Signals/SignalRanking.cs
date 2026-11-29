using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Modules.Signals;

public sealed record ReportSignalItem(string Id, SignalStatus Status, IReadOnlyList<string> EpisodeIds);
internal sealed record RankedSignalItem(ReportSignalItem Item, bool Suppressed);
internal sealed record RankedRecipientSignals(IReadOnlyList<RankedSignalItem> Items, IReadOnlyList<SignalOccurrence> Occurrences);

internal static class SignalRanking
{
    public static IReadOnlyDictionary<string, RankedRecipientSignals> ForReport(SignalDay signals,
        ReportOrganization organization, IReadOnlyList<ManagerPriority> priorities,
        IReadOnlyDictionary<string, KpiDefinition> definitions)
    {
        var occurrences = signals.Occurrences.ToDictionary(occurrence => occurrence.EpisodeId, StringComparer.Ordinal);
        var suppressed = signals.Suppressions.Select(s => (s.EpisodeId, s.ManagerId)).ToHashSet();
        var priorityByManager = priorities.ToDictionary(p => p.ManagerId, p => p.OrderedKpiIds, StringComparer.Ordinal);
        var recipients = signals.Recipients.ToLookup(view => view.ManagerId, StringComparer.Ordinal);
        var results = new Dictionary<string, RankedRecipientSignals>(StringComparer.Ordinal);
        foreach (var manager in organization.Managers)
        {
            var priority = priorityByManager.GetValueOrDefault(manager.Id) ?? [];
            var orderedPriority = priority.Select((id, index) => (id, index))
                .ToDictionary(p => p.id, p => p.index, StringComparer.Ordinal);
            var members = recipients[manager.Id].Select(view => new Member(view, occurrences[view.EpisodeId].Condition,
                suppressed.Contains((view.EpisodeId, manager.Id)))).ToArray();
            var groups = members.GroupBy(member => manager.Id == organization.Executive && member.Condition.CauseReference is { } cause
                    ? (Type: "cause", Key: cause) : (Type: "episode", Key: member.View.EpisodeId))
                .Select(group =>
                {
                    var values = group.ToArray();
                    var status = values.Any(member => member.View.Status == SignalStatus.Escalated) ? SignalStatus.Escalated :
                        values.Any(member => member.View.Status == SignalStatus.New) ? SignalStatus.New : SignalStatus.Ongoing;
                    var episodeIds = values.Select(member => member.View.EpisodeId).Order(StringComparer.Ordinal).ToArray();
                    var id = values.Length == 1 ? episodeIds[0] : IntakeFingerprint.Of(new
                    {
                        manager.Id,
                        episodeIds
                    });
                    return new Group(new(id, status, episodeIds), values);
                })
                .OrderByDescending(group => group.Item.Status == SignalStatus.Escalated)
                .ThenByDescending(group => group.Members.Max(member => member.Condition.Severity))
                .ThenBy(group => group.Members.Min(member => orderedPriority.GetValueOrDefault(member.Condition.KpiId ?? "", int.MaxValue)))
                .ThenByDescending(group => group.Members.Max(member => member.Condition.Deviation))
                .ThenByDescending(group => group.Members.Any(member => member.Condition.Kind == "monthly_target_risk" ||
                    definitions.GetValueOrDefault(member.Condition.KpiId ?? "")?.Unit.Contains("تومان", StringComparison.Ordinal) == true))
                .ThenByDescending(group => group.Members.Count(member => member.Condition.Kind is "workflow_slowdown" or "backlog"))
                .ThenByDescending(group => group.Members.Select(member => member.Condition.ScopeId).Distinct().Count())
                .ThenByDescending(group => group.Members.Max(member => member.Condition.Population ?? 0))
                .ThenBy(group => group.Item.Id, StringComparer.Ordinal)
                .Select(group => new RankedSignalItem(group.Item, group.Members.All(member => member.Suppressed))).ToArray();
            results.Add(manager.Id, new(groups, members.Select(member => occurrences[member.View.EpisodeId]).ToArray()));
        }
        return results;
    }

    private sealed record Member(SignalRecipientView View, SignalCondition Condition, bool Suppressed);
    private sealed record Group(ReportSignalItem Item, IReadOnlyList<Member> Members);
}
