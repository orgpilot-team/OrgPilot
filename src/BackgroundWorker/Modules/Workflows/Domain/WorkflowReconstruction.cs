using System.Globalization;
using System.Text.Json;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Snapshots;

namespace OrgPilot.BackgroundWorker.Modules.Workflows;

public sealed record SourceRecordReference(string Source, string Key, string ArchiveSha256, long ArchiveSize, int RecordNumber);

public sealed record WorkflowObservation(string Id, string WorkflowId, string Name, int Stage, string Label,
    string ScopeId, string OwnerId, string WorkflowOwnerId, string OwnerKpiId,
    decimal? SlaHours, bool SlaByPromise, decimal? TargetMedianHours, int? Completed, decimal? MedianHours,
    int? WithinSla, int? SlaPopulation, int? Backlog, int? Overdue, int? Abandoned,
    bool Slow, bool HasOverdue, IReadOnlyList<SourceRecordReference> Sources);

public static class WorkflowReconstruction
{
    public static IReadOnlyList<WorkflowObservation> Rebuild(DailySnapshot snapshot,
        IReadOnlyList<WorkflowStageRule> stages, CancellationToken cancellationToken = default)
    {
        var cutoff = snapshot.Cutoff.ToDateTime(TimeOnly.MaxValue);
        var orders = Load(snapshot, "orders", "order_id", "order_events", cancellationToken);
        var tickets = Load(snapshot, "tickets", "ticket_id", "ticket_events", cancellationToken);
        var leads = Load(snapshot, "crm_leads", "lead_id", "crm_lead_events", cancellationToken);
        var followUps = tickets
            .Where(ticket => ticket.Team == "T_RSP" && ticket.Category == "پیگیری سفارش" && ticket.OrderId is not null)
            .ToLookup(ticket => ticket.OrderId!, StringComparer.Ordinal);
        var orderedRules = stages
            .OrderBy(rule => rule.WorkflowId, StringComparer.Ordinal)
            .ThenBy(rule => rule.Stage);
        var result = new List<WorkflowObservation>();

        foreach (var rule in orderedRules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observations = new StageCounts(rule, snapshot, cutoff);
            var entities = rule.WorkflowId switch
            {
                "WF1" => orders.AsEnumerable(),
                "WF2" => tickets.Where(ticket => ticket.Team == "T_CMP"),
                "WF3" => leads.AsEnumerable(),
                _ => throw new InvalidDataException("Unknown workflow.")
            };

            foreach (var entity in entities)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ObserveEntity(rule, entity, followUps, observations);
            }

            result.Add(observations.Build());
        }

        return result;
    }

    private static void ObserveEntity(
        WorkflowStageRule rule,
        WorkflowEntity entity,
        ILookup<string, WorkflowEntity> followUps,
        StageCounts observations)
    {
        var start = entity.Find(rule.FromEvent);
        if (start is null)
        {
            return;
        }

        if ((rule.WorkflowId, rule.Stage) == ("WF1", 5))
        {
            foreach (var ticket in followUps[entity.Id].Where(ticket => ticket.Created.At >= start.At))
            {
                observations.Add(entity, start, ticket.Created, null, null);
            }

            return;
        }

        var end = entity.Find(rule.ToEvent);
        var terminal = rule.WorkflowId switch
        {
            "WF1" => entity.Find("cancelled"),
            "WF2" => entity.Find("resolved"),
            "WF3" => entity.Find("won/lost"),
            _ => null
        };
        if (end?.At < start.At || terminal?.At < start.At || (end is not null && terminal?.At < end.At))
        {
            return;
        }

        DateTime? abandonment = null;
        // An open lead stops waiting for qualification 14 days after first contact.
        if ((rule.WorkflowId, rule.Stage) == ("WF3", 2)
            && end is null
            && terminal is null
            && entity.Find("proposal_sent") is null)
        {
            abandonment = start.At.AddDays(14);
        }

        observations.Add(entity, start, end, terminal, abandonment);
    }

    private static List<WorkflowEntity> Load(DailySnapshot snapshot, string entitySource, string idColumn,
        string eventSource, CancellationToken cancellationToken)
    {
        var entities = new Dictionary<string, WorkflowEntity>(StringComparer.Ordinal);
        foreach (var fact in snapshot.Facts)
        {
            if (fact.Source != entitySource)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(fact.ValuesJson);
            var row = document.RootElement;
            var id = Value(row, idColumn)!;
            entities.Add(id, new(id, new(Time(row, "created_at")!.Value, Reference(fact)),
                Time(row, "promised_by"), Value(row, "team_id"), Value(row, "category"), Value(row, "order_id")));
        }

        foreach (var fact in snapshot.Facts)
        {
            if (fact.Source != eventSource)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(fact.ValuesJson);
            var row = document.RootElement;
            if (entities.TryGetValue(Value(row, idColumn)!, out var entity))
            {
                entity.AddEvent(Value(row, "event")!, new(Time(row, "at")!.Value, Reference(fact)));
            }
        }

        return entities.Values.ToList();
    }

    private static SourceRecordReference Reference(CanonicalFact fact) =>
        new(fact.Source, fact.Key, fact.Archive.Sha256, fact.Archive.Size, fact.RecordNumber);

    private static string? Value(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static DateTime? Time(JsonElement row, string name) => Value(row, name) is { } value
        ? DateTime.ParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
        : null;

    private sealed record Moment(DateTime At, SourceRecordReference Source);

    private sealed class WorkflowEntity(string id, Moment created, DateTime? promisedBy, string? team,
        string? category, string? orderId)
    {
        private readonly Dictionary<string, Moment> _events = new(StringComparer.Ordinal);
        public string Id => id;
        public Moment Created => created;
        public DateTime? PromisedBy => promisedBy;
        public string? Team => team;
        public string? Category => category;
        public string? OrderId => orderId;

        public void AddEvent(string type, Moment moment)
        {
            if (!_events.TryGetValue(type, out var previous) ||
                (type == "first_response" ? moment.At < previous.At : moment.At > previous.At))
            {
                _events[type] = moment;
            }
        }

        public Moment? Find(string type) => type switch
        {
            "created_at" => created,
            "won/lost" => _events.GetValueOrDefault("won") ?? _events.GetValueOrDefault("lost"),
            _ => _events.GetValueOrDefault(type)
        };
    }

    private sealed class StageCounts(WorkflowStageRule rule, DailySnapshot snapshot, DateTime cutoff)
    {
        private readonly List<decimal> _durations = [];
        private readonly HashSet<SourceRecordReference> _completions = [];
        private readonly HashSet<SourceRecordReference> _open = [];
        private int _population;
        private int _within;
        private int _backlog;
        private int _overdue;
        private int _abandoned;

        public void Add(WorkflowEntity entity, Moment start, Moment? end, Moment? terminal, DateTime? abandonment)
        {
            var due = rule.SlaByPromise ? entity.PromisedBy :
                rule.SlaHours is { } hours ? start.At.AddHours((double)hours) : (DateTime?)null;
            if (end is not null)
            {
                if (DateOnly.FromDateTime(end.At) != snapshot.Cutoff)
                {
                    return;
                }

                _durations.Add((end.At.Ticks - start.At.Ticks) / (decimal)TimeSpan.TicksPerHour);
                _completions.Add(entity.Created.Source);
                _completions.Add(start.Source);
                _completions.Add(end.Source);
                if (due is null)
                {
                    return;
                }

                _population++;
                if (end.At <= due)
                {
                    _within++;
                }
            }
            else if (terminal is null)
            {
                _open.Add(entity.Created.Source);
                _open.Add(start.Source);
                if (abandonment <= cutoff)
                {
                    _abandoned++;
                }
                else
                {
                    _backlog++;
                    if (due < cutoff)
                    {
                        _overdue++;
                    }
                }
            }
        }

        public WorkflowObservation Build()
        {
            string[] depends = (rule.WorkflowId, rule.Stage) switch
            {
                ("WF1", 5) => ["orders", "order_events", "tickets"],
                ("WF1", _) => ["orders", "order_events"],
                ("WF2", _) => ["tickets", "ticket_events"],
                _ => ["crm_leads", "crm_lead_events"]
            };
            var gaps = snapshot.Issues.Where(i => (i.Type is "missing" or "invalid") && depends.Contains(i.Source)).ToArray();
            var currentAvailable = !gaps.Any(i => i.EffectiveDate is null || i.EffectiveDate == snapshot.Cutoff);
            var canObserveBacklog = gaps.Length == 0 && (rule.WorkflowId, rule.Stage) != ("WF1", 5);
            decimal? median = currentAvailable && _durations.Count > 0 ? Median(_durations) : null;
            var sources = (currentAvailable ? _completions : []).Concat(canObserveBacklog ? _open : [])
                .Distinct().OrderBy(r => r.Source, StringComparer.Ordinal).ThenBy(r => r.ArchiveSha256, StringComparer.Ordinal)
                .ThenBy(r => r.RecordNumber).ThenBy(r => r.Key, StringComparer.Ordinal).ToArray();
            var id = IntakeFingerprint.Of(new
            {
                snapshot.Id,
                rule.WorkflowId,
                rule.Stage
            });
            var hasSla = rule.SlaHours is not null || rule.SlaByPromise;
            return new(id, rule.WorkflowId, rule.WorkflowName, rule.Stage, rule.Label, rule.ScopeId, rule.OwnerId,
                rule.WorkflowOwnerId, rule.OwnerKpiId, rule.SlaHours, rule.SlaByPromise, rule.TargetMedianHours,
                currentAvailable ? _durations.Count : null, median, currentAvailable && hasSla ? _within : null,
                currentAvailable && hasSla ? _population : null, canObserveBacklog ? _backlog : null,
                canObserveBacklog && hasSla ? _overdue : null,
                canObserveBacklog && (rule.WorkflowId, rule.Stage) == ("WF3", 2) ? _abandoned : null,
                median > rule.TargetMedianHours, canObserveBacklog && _overdue > 0, sources);
        }
    }

    internal static decimal Median(List<decimal> values)
    {
        values.Sort();
        var middle = values.Count / 2;
        return values.Count % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
    }
}
