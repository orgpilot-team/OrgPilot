using System.Globalization;
using System.Text.Json;
using OrgPilot.BackgroundWorker.Modules.Snapshots;

namespace OrgPilot.BackgroundWorker.Modules.Workflows;

/// <summary>Control Room cohort observations, separate from legacy report and signal semantics.</summary>
public sealed record WorkflowControlStageObservation(
    WorkflowStageRule Rule, int Completed, decimal? MedianHours, int Eligible, int WithinSla,
    int Open, int Overdue, decimal? MedianOpenAgeHours, int Opening,
    IReadOnlyDictionary<string, int> Daily, IReadOnlyDictionary<string, int> Closing,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> CityStock,
    bool DailyComplete, bool StockComplete, bool SourceGap, bool CurrentSourceGap, bool? Slow, bool? HasOverdue)
{
    public string Bottleneck => (Rule.WorkflowId, Rule.Stage) == ("WF1", 5) ? "not-applicable" :
        Slow == true || HasOverdue == true ? "detected" :
        Slow == false && HasOverdue == false ? "not-detected" : "unknown";
}

public static class WorkflowControlObservations
{
    private sealed class Case(string id, DateTime created, DateTime? promise, string? team, string? category,
        string? order, string? city)
    {
        public string Id { get; } = id;
        public DateTime Created { get; } = created;
        public DateTime? Promise { get; } = promise;
        public string? Team { get; } = team;
        public string? Category { get; } = category;
        public string? Order { get; } = order;
        public string? City { get; } = city;
        public Dictionary<string, List<DateTime>> Events { get; } = new(StringComparer.Ordinal);

        public DateTime? First(string name, DateTime? from = null, DateTime? through = null) =>
            Events.TryGetValue(name, out var dates)
                ? dates.Where(at => (from is null || at >= from) && (through is null || at <= through))
                    .Select(at => (DateTime?)at).Min()
                : null;

        public DateTime? Last(string name) => Events.TryGetValue(name, out var dates)
            ? dates.Select(at => (DateTime?)at).Max() : null;

        public DateTime? Event(string name, string workflow) => name switch
        {
            "created_at" => Created,
            "won/lost" => Last("won") ?? Last("lost"),
            "first_response" => First(name, Created),
            "resolved" when workflow == "WF2" => First(name, Created),
            "inspected" when workflow == "WF2" => First("first_response", Created) is { } response
                ? First(name, response, First("resolved", Created)) : null,
            _ => Last(name)
        };
    }

    private sealed class Counts
    {
        public List<decimal> Durations { get; } = [];
        public List<decimal> Ages { get; } = [];
        public SortedDictionary<string, int> Daily { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> Closing { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, IReadOnlyDictionary<string, int>> Cities { get; } = new(StringComparer.Ordinal);
        public int Opening { get; set; }
        public void AddDaily(string key) => Increment(Daily, key);
        public void AddClosing(string key) => Increment(Closing, key);
    }

    private static void Increment(IDictionary<string, int> groups, string key) =>
        groups[key] = groups.TryGetValue(key, out var value) ? value + 1 : 1;

    private static int Count(IReadOnlyDictionary<string, int> groups, string key) =>
        groups.TryGetValue(key, out var value) ? value : 0;

    private static decimal Hours(TimeSpan duration) => duration.Ticks / (decimal)TimeSpan.TicksPerHour;
    private static decimal? Median(List<decimal> values) => values.Count == 0 ? null : WorkflowReconstruction.Median(values);

    public static IReadOnlyList<WorkflowControlStageObservation> Rebuild(DailySnapshot snapshot,
        IReadOnlyList<WorkflowStageRule> rules, CancellationToken cancellationToken = default)
    {
        var end = snapshot.Cutoff.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var orders = Load(snapshot, "orders", "order_id", "order_events", end, cancellationToken);
        var tickets = Load(snapshot, "tickets", "ticket_id", "ticket_events", end, cancellationToken);
        var leads = Load(snapshot, "crm_leads", "lead_id", "crm_lead_events", end, cancellationToken);
        var result = new List<WorkflowControlStageObservation>();

        foreach (var rule in rules.OrderBy(rule => rule.WorkflowId, StringComparer.Ordinal).ThenBy(rule => rule.Stage))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var counts = new Counts();
            var key = (rule.WorkflowId, rule.Stage);
            var sources = rule.WorkflowId switch
            {
                "WF1" when rule.Stage == 5 => new[] { "orders", "order_events", "tickets" },
                "WF1" => new[] { "orders", "order_events" },
                "WF2" => new[] { "tickets", "ticket_events" },
                "WF3" => new[] { "crm_leads", "crm_lead_events" },
                _ => throw new InvalidDataException("Unknown workflow.")
            };
            var gaps = snapshot.Issues.Where(issue => (issue.Type is "missing" or "invalid") &&
                sources.Contains(issue.Source) && (issue.EffectiveDate is null || issue.EffectiveDate <= snapshot.Cutoff))
                .ToArray();

            if (key == ("WF1", 5))
            {
                var linked = new HashSet<string>(StringComparer.Ordinal);
                foreach (var ticket in tickets.Values.Where(ticket => ticket.Team == "T_RSP" &&
                    ticket.Category == "پیگیری سفارش" && InDay(ticket.Created, end)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (ticket.Order is null || !orders.TryGetValue(ticket.Order, out var order) ||
                        order.Last("delivered") is not { } delivered)
                    {
                        counts.AddDaily("unverified-link");
                    }
                    else if (ticket.Created < delivered)
                    {
                        counts.AddDaily("pre-delivery-contact");
                    }
                    else
                    {
                        linked.Add(order.Id);
                        counts.Durations.Add(Hours(ticket.Created - delivered));
                    }
                }
                counts.Daily["unique-orders"] = linked.Count;
            }
            else
            {
                var cases = rule.WorkflowId switch
                {
                    "WF1" => orders.Values.AsEnumerable(),
                    "WF2" => tickets.Values.Where(ticket => ticket.Team == "T_CMP"),
                    _ => leads.Values.AsEnumerable()
                };
                foreach (var item in cases)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Observe(rule, item, end, counts);
                }
            }

            if (key == ("WF3", 1))
            {
                var matureStart = end.AddDays(-2);
                foreach (var lead in leads.Values.Where(lead => lead.Created >= matureStart && lead.Created < end.AddDays(-1)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    counts.AddDaily("mature-eligible");
                    if (lead.Last("first_contact") is { } contact && contact >= lead.Created &&
                        contact <= lead.Created.AddHours(24))
                        counts.AddDaily("mature-within-sla");
                }
            }

            var optional = key == ("WF1", 5);
            var dailyComplete = gaps.Length == 0 && Count(counts.Daily, "incomplete-chain") == 0 &&
                Count(counts.Daily, "conflicting-outcome") == 0;
            var stockComplete = gaps.Length == 0 && !optional && key != ("WF1", 1) && key != ("WF2", 2) &&
                Count(counts.Closing, "missing-promise") == 0 && Count(counts.Closing, "reopened-pending") == 0 &&
                Count(counts.Closing, "unknown-progression") == 0 &&
                Count(counts.Closing, "conflicting-outcome") == 0 &&
                Count(counts.Daily, "incomplete-chain") == 0;
            var median = Median(counts.Durations);
            var overdue = Count(counts.Closing, "overdue");
            bool? slow = !optional && dailyComplete && median is { } observed && rule.TargetMedianHours is { } target
                ? observed > target : null;
            // A confirmed overdue case is evidence even in a partially observed stock. Source gaps,
            // however, may hide an exit or completion, so cannot prove active overdue work.
            bool? hasOverdue = optional || gaps.Length > 0 ? null :
                overdue > 0 ? true : stockComplete ? false : null;
            result.Add(new(rule, counts.Durations.Count, median, Count(counts.Daily, "eligible"),
                Count(counts.Daily, "within-sla"), Count(counts.Closing, "open"), overdue,
                Median(counts.Ages), counts.Opening, counts.Daily, counts.Closing, counts.Cities,
                dailyComplete, stockComplete, gaps.Length > 0,
                gaps.Any(issue => issue.EffectiveDate is null || issue.EffectiveDate == snapshot.Cutoff), slow, hasOverdue));
        }

        return result;
    }

    private static bool InDay(DateTime at, DateTime end) => at >= end.AddDays(-1) && at < end;

    private static void Observe(WorkflowStageRule rule, Case item, DateTime cutoff, Counts counts)
    {
        var key = (rule.WorkflowId, rule.Stage);
        var start = item.Event(rule.FromEvent, rule.WorkflowId);
        var end = item.Event(rule.ToEvent, rule.WorkflowId);
        var terminal = rule.WorkflowId switch
        {
            "WF1" => item.Last("cancelled"),
            "WF2" => item.First("resolved", item.Created),
            _ => item.Last("won") ?? item.Last("lost")
        };

        if (key == ("WF3", 4) && item.Last("won") is { } won && item.Last("lost") is { } lost)
        {
            if (InDay(won > lost ? won : lost, cutoff)) counts.AddDaily("conflicting-outcome");
            counts.AddClosing("conflicting-outcome");
            return;
        }

        if (key == ("WF2", 3) && terminal is { } resolved && item.Last("reopened") is { } reopened &&
            reopened >= resolved)
        {
            if (item.Last("resolved") <= reopened) counts.AddClosing("reopened-pending");
            if (InDay(reopened, cutoff)) counts.AddDaily("reopened");
        }

        if (key == ("WF2", 1) && end is null && (item.Last("inspected") ?? terminal) is { } downstream)
        {
            if (InDay(downstream, cutoff)) counts.AddDaily("incomplete-chain");
            return;
        }
        if (key == ("WF2", 3) && start is null)
        {
            if (item.Last("inspected") is { } inspection && InDay(terminal ?? inspection, cutoff))
                counts.AddDaily("incomplete-chain");
            return;
        }
        if (start is not { } began || end < began || terminal < began)
        {
            if (end is { } invalid && InDay(invalid, cutoff)) counts.AddDaily("incomplete-chain");
            return;
        }
        if (rule.WorkflowId == "WF1" && end is { } completed && terminal < completed)
        {
            if (InDay(completed, cutoff)) counts.AddDaily("incomplete-chain");
            end = null;
        }
        var due = rule.SlaByPromise ? item.Promise :
            rule.SlaHours is { } hours ? began.AddHours((double)hours) : (DateTime?)null;
        var opening = Stock(key, item, began, end, terminal, cutoff.AddDays(-1));
        if (opening == "open") counts.Opening++;
        var closing = Stock(key, item, began, end, terminal, cutoff);
        if (closing is not null) counts.AddClosing(closing);
        if (closing == "open")
        {
            counts.Ages.Add(Hours(cutoff - began));
            if (due is null) counts.AddClosing("missing-promise");
            else if (due < cutoff) counts.AddClosing("overdue");
            if (key == ("WF1", 4) && item.City is { Length: > 0 } city)
            {
                if (!counts.Cities.TryGetValue(city, out var existing))
                    counts.Cities[city] = existing = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var groups = (IDictionary<string, int>)existing;
                Increment(groups, "open");
                if (due < cutoff) Increment(groups, "overdue");
            }
        }

        if (InDay(began, cutoff)) counts.AddDaily("entered");
        if (terminal is { } exit && InDay(exit, cutoff) && (end is null || exit < end) &&
            !(key == ("WF3", 2) && began.AddDays(14) < exit))
        {
            counts.AddDaily(rule.WorkflowId == "WF1" ? "cancelled" : "other-exit");
        }
        if (key == ("WF2", 2) && terminal is { } bypass && InDay(bypass, cutoff) && end is null)
            counts.AddDaily(item.Last("inspected") is null ? "observed-bypass" : "unknown-route");
        if (key == ("WF3", 2))
        {
            var abandoned = began.AddDays(14);
            var progress = new[] { end, terminal, item.Last("proposal_sent") }.Min();
            if (InDay(abandoned, cutoff) && (progress is null || progress > abandoned))
                counts.AddDaily("abandonment-exit");
            if (progress is { } resumed && abandoned < resumed && resumed < cutoff)
            {
                counts.AddClosing("historical-abandonment");
                if (InDay(resumed, cutoff)) counts.AddDaily("progress-after-abandonment");
            }
        }

        if (end is not { } finished || !InDay(finished, cutoff)) return;
        counts.Durations.Add(Hours(finished - began));
        if (due is null) counts.AddDaily("missing-promise");
        else
        {
            counts.AddDaily("eligible");
            counts.AddDaily(finished <= due ? "within-sla" : "late");
        }
        if (key == ("WF3", 4))
            counts.AddDaily(item.Last("won") is not null ? "won" : "lost");
    }

    private static string? Stock((string, int) key, Case item, DateTime start, DateTime? end,
        DateTime? terminal, DateTime at)
    {
        if (start >= at || end < at || terminal < at) return null;
        if (key == ("WF1", 1)) return item.Last("payment_failed") < at ? "failed-unpaid" : "unknown-unpaid";
        if (key == ("WF2", 2)) return "unknown-route";
        if (key == ("WF3", 2) && start.AddDays(14) < at)
            return item.Last("proposal_sent") < at ? "unknown-progression" : "abandoned";
        return "open";
    }

    private static Dictionary<string, Case> Load(DailySnapshot snapshot, string source, string idField,
        string eventSource, DateTime cutoff, CancellationToken cancellationToken)
    {
        var cases = new Dictionary<string, Case>(StringComparer.Ordinal);
        foreach (var fact in snapshot.Facts.Where(fact => fact.Source == source))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(fact.ValuesJson);
            var row = json.RootElement;
            if (Value(row, idField) is not { } id || Timestamp(row, "created_at") is not { } created || created >= cutoff)
                continue;
            cases.Add(id, new(id, created, Timestamp(row, "promised_by"), Value(row, "team_id"),
                Value(row, "category"), Value(row, "order_id"), Value(row, "city")));
        }
        foreach (var fact in snapshot.Facts.Where(fact => fact.Source == eventSource))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var json = JsonDocument.Parse(fact.ValuesJson);
            var row = json.RootElement;
            if (Value(row, idField) is not { } id || !cases.TryGetValue(id, out var item) ||
                Value(row, "event") is not { } name || Timestamp(row, "at") is not { } at ||
                at >= cutoff) continue;
            if (!item.Events.TryGetValue(name, out var dates)) item.Events[name] = dates = [];
            dates.Add(at);
        }
        return cases;
    }

    private static string? Value(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static DateTime? Timestamp(JsonElement row, string name) =>
        Value(row, name) is { } value ? DateTime.ParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : null;
}
