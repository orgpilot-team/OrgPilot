using System.Globalization;
using System.Text.Json;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Modules.Workflows;

/// <summary>Builds the aggregate-only Control Room consumption model from a pinned Worker projection.</summary>
public sealed record WorkflowControlCohort(string? NumeratorGroup, int Numerator, int Eligible, int Excluded,
    IReadOnlyDictionary<string, decimal?>? Details = null);

public static class WorkflowControlProjection
{
    public const string EvaluationVersion = "workflow-control-v1";

    private static readonly string[] Workflows = ["WF1", "WF2", "WF3"];
    private static readonly string[] WorkflowKpis = ["K_WF1_SLA", "K_WF2_SLA", "K_WF3_SLA_7D"];
    private static readonly int[] StageCounts = [5, 3, 4];
    private static readonly Dictionary<string, (string[] Direct, string[] Context)> StageKpis = new(StringComparer.Ordinal)
    {
        ["WF1.1"] = (["K_SAL_PAYFAIL", "K_SAL_PAYFAIL_BY_CH"], ["K_ORG_ORDERS", "K_SAL_CONV"]),
        ["WF1.2"] = (["K_WH_PICK_MED", "K_WH_PICK_12H_PCT", "K_WH_BACKLOG"], ["K_OPS_PICK_MED"]),
        ["WF1.3"] = (["K_SHP_HANDOVER_MED"], ["K_SHP_ONTIME"]),
        ["WF1.4"] = (["K_SHP_ONTIME", "K_SHP_ONTIME_BY_CITY"], ["K_SHP_DELIV_DAYS_MED"]),
        ["WF1.5"] = ([], ["K_RSP_TICKETS_BY_CAT", "K_RSP_FRT_MED"]),
        ["WF2.1"] = ([], ["K_CMP_TICKETS", "K_CMP_BACKLOG", "K_RSP_FRT_MED"]),
        ["WF2.2"] = (["K_WH_INSPECT_MED"], []),
        ["WF2.3"] = ([], ["K_CMP_RES_MED", "K_CMP_RES_48H_PCT", "K_CMP_BACKLOG"]),
        ["WF3.1"] = (["K_ENT_FC_SLA"], ["K_DIG_LEADS", "K_DIG_CPL_7D"]),
        ["WF3.2"] = ([], ["K_ENT_FC_SLA"]),
        ["WF3.3"] = ([], []),
        ["WF3.4"] = (["K_ENT_PIPELINE", "K_ENT_WINRATE_30D"], ["K_ENT_CONTRACT_MTD"])
    };
    private static readonly Dictionary<string, string> GroupLabels = new(StringComparer.Ordinal)
    {
        ["completed"] = "تکمیل معتبر", ["eligible"] = "مشمول", ["within-sla"] = "در مهلت",
        ["late"] = "تکمیل دیرهنگام", ["open"] = "کار فعال", ["overdue"] = "کار معوق",
        ["opening"] = "موجودی آغاز", ["entered"] = "ورود", ["other-exit"] = "سایر خروج‌ها",
        ["cancelled"] = "لغو پیش از تکمیل", ["abandoned"] = "رهاشده در برش",
        ["abandonment-exit"] = "خروج بر اثر رهاشدن", ["historical-abandonment"] = "رهاشدن پیش از پیشرفت بعدی",
        ["progress-after-abandonment"] = "پیشرفت بعد از رهاشدن", ["unknown-progression"] = "پیشرفت نامعلوم",
        ["failed-unpaid"] = "ناموفق و پرداخت‌نشده", ["unknown-unpaid"] = "پرداخت‌نشده با وضعیت نامعلوم",
        ["missing-promise"] = "وعدهٔ تحویل ناموجود", ["incomplete-chain"] = "زنجیرهٔ ناقص",
        ["unknown-route"] = "مسیر نامعلوم", ["observed-bypass"] = "عبور مشاهده‌شده بدون بازرسی",
        ["reopened"] = "بازگشایی مشاهده‌شده", ["reopened-pending"] = "بازگشایی در انتظار نتیجهٔ معلوم",
        ["unverified-link"] = "پیوند تأییدنشده", ["pre-delivery-contact"] = "تماس پیش از تحویل",
        ["unique-orders"] = "سفارش یکتای دارای پیگیری", ["won"] = "برد", ["lost"] = "باخت",
        ["conflicting-outcome"] = "خروج متناقض"
    };

    private static readonly Dictionary<string, (string Basis, string Grain)> OfficialPopulations = new(StringComparer.Ordinal)
    {
        ["K_WF1_SLA"] = ("delivered", "order"),
        ["K_WF2_SLA"] = ("resolved", "ticket"),
        ["K_WF3_SLA_7D"] = ("closed", "lead"),
        ["K_SAL_PAYFAIL"] = ("order-created", "order"),
        ["K_SAL_PAYFAIL_BY_CH"] = ("order-created", "order"),
        ["K_ORG_ORDERS"] = ("order-created", "order"),
        ["K_SAL_CONV"] = ("order-and-session-day", "aggregate-input"),
        ["K_WH_PICK_MED"] = ("picked", "order"),
        ["K_WH_PICK_12H_PCT"] = ("picked", "order"),
        ["K_WH_BACKLOG"] = ("warehouse-backlog", "order"),
        ["K_OPS_PICK_MED"] = ("picked", "order"),
        ["K_SHP_HANDOVER_MED"] = ("handed-over", "order"),
        ["K_SHP_ONTIME"] = ("delivered", "order"),
        ["K_SHP_ONTIME_BY_CITY"] = ("delivered", "order"),
        ["K_SHP_DELIV_DAYS_MED"] = ("delivered", "order"),
        ["K_RSP_FRT_MED"] = ("first-response", "ticket"),
        ["K_RSP_TICKETS_BY_CAT"] = ("ticket-created", "ticket"),
        ["K_CMP_TICKETS"] = ("ticket-created", "ticket"),
        ["K_CMP_BACKLOG"] = ("complaint-backlog", "ticket"),
        ["K_WH_INSPECT_MED"] = ("inspected", "ticket"),
        ["K_CMP_RES_MED"] = ("resolved", "ticket"),
        ["K_CMP_RES_48H_PCT"] = ("resolved", "ticket"),
        ["K_ENT_FC_SLA"] = ("first-contact", "lead"),
        ["K_DIG_LEADS"] = ("paid-acquisition-day", "aggregate-input"),
        ["K_DIG_CPL_7D"] = ("paid-acquisition-day", "aggregate-input"),
        ["K_ENT_PIPELINE"] = ("proposal-backlog", "opportunity"),
        ["K_ENT_WINRATE_30D"] = ("closed", "lead"),
        ["K_ENT_CONTRACT_MTD"] = ("contract-win", "lead")
    };
    private sealed record Row(string ResultId, string Relation);
    private sealed record Measure(string Availability, decimal? Value);

    public static JsonElement? Build(ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, IReadOnlyList<WorkflowStageRule> rules, OrganizationRevision organization,
        CancellationToken token = default,
        IReadOnlyDictionary<(string Kpi, string? Dimension), WorkflowControlCohort>? cohorts = null)
    {
        var snapshot = projection.Snapshot;
        // Never reconstruct missing product registry definitions from the development dataset.
        if (rules.Count != 12 || !WorkflowKpis.All(definitions.ContainsKey) ||
            !StageKpis.Keys.All(id => rules.Any(rule => $"{rule.WorkflowId}.{rule.Stage}" == id)) ||
            WorkflowKpis.Any(id => definitions[id].Rule != "threshold" || definitions[id].Target is null ||
                definitions[id].Warn is null || definitions[id].Crit is null) ||
            organization.Units.Count(unit => unit.ParentId is null) != 1)
        {
            return null;
        }
        var root = organization.Units.Single(unit => unit.ParentId is null).Id;
        // The workflow policy currently authorizes the organization scope defined by the
        // existing workflow evidence projection. Do not silently relabel an unrelated root.
        if (root != "ORG") return null;
        var observations = WorkflowControlObservations.Rebuild(snapshot, rules, token);
        var builder = new Builder(projection, definitions, runs, organization, root, cohorts ?? new Dictionary<(string, string?), WorkflowControlCohort>());
        var workflows = new List<object>();
        for (var index = 0; index < Workflows.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var id = Workflows[index];
            var kpi = WorkflowKpis[index];
            var stageObservations = observations.Where(item => item.Rule.WorkflowId == id).ToArray();
            if (stageObservations.Length != StageCounts[index] || builder.Official(kpi).Count != 1) return null;
            var stageViews = stageObservations.Select(item => builder.Stage(item, kpi)).ToArray();
            var assessed = stageObservations.Count(item => item.Bottleneck is "detected" or "not-detected");
            var applicable = stageObservations.Count(item => item.Bottleneck != "not-applicable");
            var detected = stageObservations.Count(item => item.Bottleneck == "detected");
            workflows.Add(new
            {
                id, label = stageObservations[0].Rule.WorkflowName,
                scopeIds = stageObservations.Select(item => item.Rule.ScopeId).Distinct(StringComparer.Ordinal).ToArray(),
                ownership = builder.Owner(root),
                availability = builder.Availability(kpi) == "available" &&
                    stageObservations.All(item => item.DailyComplete && (item.Rule.WorkflowId == "WF1" && item.Rule.Stage == 5 || item.StockComplete)) ? "available" :
                    builder.Availability(kpi) == "available" ? "partial" : builder.Availability(kpi),
                kpiResultId = kpi,
                bottleneckSummary = new
                {
                    count = new Measure(assessed == applicable ? "available" : assessed == 0 ? "missing" : "partial",
                        assessed == 0 && applicable > 0 ? null : detected),
                    assessedStages = assessed, applicableStages = applicable, policyVersion = EvaluationVersion
                },
                stages = stageViews
            });
        }
        var date = snapshot.Cutoff;
        var through = snapshot.Versions.Restatement is { } restatement
            ? date.AddDays(restatement.KnowledgeThroughDropDay - (snapshot.ReportDay - 1)) : date;
        var identity = new
        {
            id = snapshot.Id, observationDate = Date(date), eventCutoffExclusive = Instant(date.AddDays(1), TimeOnly.MinValue),
            sourceArrivalCutoff = new { kind = "dataset-drop", throughDate = Date(through) },
            revision = snapshot.Versions.Restatement is null ? "original" : "restated"
        };
        return JsonSerializer.SerializeToElement(new
        {
            snapshot = identity, provenance = new { kind = "backend" },
            versions = new { configuration = snapshot.Versions.Configuration, organization = snapshot.Versions.Organization,
                evaluation = EvaluationVersion },
            organizationScopeId = root, freshness = "current",
            definitions = builder.Definitions, populations = builder.Populations, results = builder.Results, workflows
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Instant(DateOnly date, TimeOnly time) =>
        new DateTimeOffset(date.ToDateTime(time), TimeSpan.FromMinutes(210)).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
    private static object Day(DateOnly date, string basis, int width = 1, string kind = "day") =>
        new { kind, startDate = Date(date.AddDays(1 - width)), endDate = Date(date), basis };
    private static object Stock(DateOnly date, string basis, TimeOnly time, string boundary) =>
        new { kind = "as-of", at = Instant(date, time), boundary, basis };
    private static object Cover(string status, params string[] reasons) => new
    {
        status = status switch { "available" => "complete", "missing" => "unknown", _ => status }, reasonCodes = reasons
    };
    private static Measure Reading(decimal? value, string status) => new(status, value);
    private static Measure Count(decimal? value, string status) =>
        new(value is null && status == "available" ? "missing" : status,
            status is "missing" or "not-applicable" || status == "partial" && value == 0 ? null : value);
    private static object Deviation(decimal value, decimal target) =>
        new { difference = value - target, relation = value == target ? "at" : value > target ? "above" : "below" };

    private sealed class Builder(ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, OrganizationRevision organization, string root,
        IReadOnlyDictionary<(string Kpi, string? Dimension), WorkflowControlCohort> cohorts)
    {
        public SortedDictionary<string, object> Definitions { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, object> Populations { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, object> Results { get; } = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IReadOnlyList<string>> _official = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _availability = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _severity = new(StringComparer.Ordinal);
        private DateOnly DateOfObservation => projection.Snapshot.Cutoff;

        public string Availability(string result) => _availability.GetValueOrDefault(result, "missing");
        public object Owner(string scope) => new
        {
            kind = "assigned", scopeId = scope,
            role = scope == root ? "مدیر ارشد" : organization.Teams.Any(team => team.Id == scope) ? "سرپرست تیم" : "مدیر واحد"
        };
        private void Population(string id, string scope, object period, string grain, string status,
            Dictionary<string, Measure> groups, params string[] reasons) =>
            Populations.Add(id, new { scopeId = scope, period, grain, coverage = Cover(status, reasons), groups });

        private Row Group(string population, string group, object? dimension = null)
        {
            var id = $"{population}:{group}";
            var metric = $"stage.{group}";
            Definitions.TryAdd(metric, new { kind = "supplementary", label = GroupLabels[group], unit = "count",
                precision = 0, rule = new { kind = "informational" } });
            var result = new Dictionary<string, object> { ["metricId"] = metric, ["populationId"] = population,
                ["reading"] = new { kind = "count", groupId = group }, ["evaluation"] = new { severity = "undefined" } };
            if (dimension is not null) result["dimension"] = dimension;
            Results.Add(id, result);
            _severity[id] = "undefined";
            return new(id, "supplementary");
        }

        private Row Scalar(string stage, string key, string label, string unit, string population, Measure value,
            decimal? target = null, string? numerator = null, string? denominator = null, object? dimension = null,
            string? suffix = null, string? contributing = null)
        {
            var metric = $"stage.{key}" + (target is null ? "" : "." + stage);
            var id = $"{stage}:{key}" + (suffix is null ? "" : ":" + suffix);
            var metadata = new Dictionary<string, object>
            {
                ["kind"] = "supplementary", ["label"] = label, ["unit"] = unit, ["precision"] = 2,
                ["rule"] = target is { } t ? new { kind = "target-only", target = t } : (object)new { kind = "informational" }
            };
            if (target is not null) metadata["direction"] = "lower-is-better";
            Definitions.TryAdd(metric, metadata);
            var severity = target is null ? "undefined" :
                value.Availability == "available" && value.Value is { } observed ? observed > target ? "warning" : "normal" : "unknown";
            var evaluation = new Dictionary<string, object> { ["severity"] = severity };
            if (target is { } goal && value.Value is { } readingValue) evaluation["targetDeviation"] = Deviation(readingValue, goal);
            var reading = new Dictionary<string, object> { ["kind"] = "scalar", ["observation"] = value };
            if (numerator is not null && denominator is not null)
            {
                reading["numeratorGroupId"] = numerator;
                reading["denominatorGroupId"] = denominator;
            }
            var result = new Dictionary<string, object> { ["metricId"] = metric, ["populationId"] = population,
                ["reading"] = reading, ["evaluation"] = evaluation };
            if (dimension is not null) result["dimension"] = dimension;
            if (contributing is not null) result["contributingGroupId"] = contributing;
            Results.Add(id, result);
            _severity[id] = severity;
            return new(id, "supplementary");
        }

        public object Stage(WorkflowControlStageObservation item, string workflowKpi)
        {
            var rule = item.Rule;
            var stage = $"{rule.WorkflowId}.{rule.Stage}";
            var optional = stage == "WF1.5";
            var grain = rule.WorkflowId == "WF1" ? optional ? "ticket" : "order" : rule.WorkflowId == "WF2" ? "ticket" : "lead";
            var scope = stage == "WF3.1" ? root : rule.ScopeId;
            var dayStatus = item.CurrentSourceGap ? "missing" : item.DailyComplete ? "available" : "partial";
            var stockStatus = item.SourceGap ? "missing" : item.StockComplete ? "available" : "partial";
            var daily = $"{stage}:daily";
            var closing = $"{stage}:closing";
            var rows = new List<Row>();
            var dayGroups = new Dictionary<string, Measure>(StringComparer.Ordinal)
            {
                ["completed"] = Count(item.Completed, dayStatus)
            };
            var groupKeys = optional ? new[] { "pre-delivery-contact", "unverified-link" } :
                new[] { "eligible", "within-sla", "late", "incomplete-chain" };
            foreach (var group in groupKeys) dayGroups[group] = Count(item.Daily.GetValueOrDefault(group), dayStatus);
            if (stage == "WF1.4") dayGroups["missing-promise"] = Count(item.Daily.GetValueOrDefault("missing-promise"), dayStatus);
            if (stage == "WF3.4")
                foreach (var key in new[] { "won", "lost", "conflicting-outcome" })
                    dayGroups[key] = Count(item.Daily.GetValueOrDefault(key), dayStatus);
            var dayPeriod = Day(DateOfObservation, optional ? "ticket-created" : rule.ToEvent);
            Population(daily, scope, dayPeriod, grain, dayStatus, dayGroups,
                dayStatus == "available" ? [] : ["source-or-chain-gap"]);
            rows.AddRange(dayGroups.Keys.Select(group => Group(daily, group)));
            var median = Reading(dayStatus == "missing" ? null : item.MedianHours is { } elapsed ? decimal.Round(elapsed, 6) : null,
                dayStatus == "available" && item.MedianHours is null ? "empty-eligible-population" : dayStatus);
            rows.Add(Scalar(stage, "elapsed-median", "میانهٔ زمان", "hours", daily, median, rule.TargetMedianHours, contributing: "completed"));
            if (optional)
            {
                var linked = $"{stage}:linked-orders";
                Population(linked, scope, dayPeriod, "order", dayStatus,
                    new() { ["unique-orders"] = Count(item.Daily.GetValueOrDefault("unique-orders"), dayStatus) });
                rows.Add(Group(linked, "unique-orders"));
            }
            else
            {
                var rateStatus = dayStatus == "available" && item.Daily.GetValueOrDefault("missing-promise") > 0
                    ? "partial" : dayStatus;
                var ratio = item.Eligible == 0 || dayGroups["within-sla"].Value is null || dayGroups["eligible"].Value is null
                    ? null : (decimal?)(100m * item.WithinSla / item.Eligible);
                if (rateStatus == "available" && item.Eligible == 0) rateStatus = "empty-eligible-population";
                rows.Add(Scalar(stage, "sla", "رعایت تعهد زمانی مرحله", "percent", daily, Reading(ratio, rateStatus),
                    numerator: "within-sla", denominator: "eligible"));
                var stockKeys = new List<string> { "open", "overdue" };
                if (stage == "WF1.1") stockKeys.AddRange(["failed-unpaid", "unknown-unpaid"]);
                if (stage == "WF1.4") stockKeys.Add("missing-promise");
                if (stage == "WF2.2") stockKeys.Add("unknown-route");
                if (stage == "WF2.3") stockKeys.Add("reopened-pending");
                if (stage == "WF3.2") stockKeys.AddRange(["abandoned", "historical-abandonment", "unknown-progression"]);
                var stockGroups = stockKeys.ToDictionary(key => key, key =>
                    Count(item.Closing.GetValueOrDefault(key), item.SourceGap ? "missing" :
                        (key is "open" or "overdue") && (stage is "WF1.1" or "WF2.2") ? "missing" :
                        key == "overdue" && item.HasOverdue is null ? "partial" :
                        key == "open" && !item.StockComplete ? "partial" : "available"), StringComparer.Ordinal);
                Population(closing, scope, Stock(DateOfObservation.AddDays(1), "end-of-business-day", TimeOnly.MinValue, "exclusive"),
                    grain, stockStatus, stockGroups, stockStatus == "available" ? [] : ["stock-coverage-incomplete"]);
                rows.AddRange(stockKeys.Select(group => Group(closing, group)));
                if (stage == "WF1.4")
                {
                    foreach (var (city, cityCounts) in item.CityStock)
                    {
                        var id = $"{stage}:closing:{city}";
                        var cityGroups = new Dictionary<string, Measure>
                        {
                            ["open"] = Count(cityCounts.GetValueOrDefault("open"), stockStatus),
                            ["overdue"] = Count(cityCounts.GetValueOrDefault("overdue"), stockStatus)
                        };
                        Population(id, scope, Stock(DateOfObservation.AddDays(1), "end-of-business-day", TimeOnly.MinValue, "exclusive"),
                            grain, stockStatus, cityGroups);
                        rows.AddRange(cityGroups.Keys.Select(group => Group(id, group, new { key = "city", value = city })));
                    }
                }
                if (stage is "WF1.2" or "WF1.4" or "WF3.2" or "WF3.3")
                {
                    var opening = $"{stage}:opening";
                    Population(opening, scope, Stock(DateOfObservation, "start-of-business-day", TimeOnly.MinValue, "exclusive"),
                        grain, item.SourceGap ? "missing" : "available", new() { ["opening"] = Count(item.Opening, item.SourceGap ? "missing" : "available") });
                    rows.Add(Group(opening, "opening"));
                }
                var flowKeys = new List<string>();
                if (stage != "WF2.2") flowKeys.Add("entered");
                if (rule.WorkflowId == "WF1") flowKeys.Add("cancelled");
                if (stage == "WF2.2") flowKeys.AddRange(["observed-bypass", "unknown-route"]);
                if (stage == "WF2.3") flowKeys.Add("reopened");
                if (stage is "WF2.1" or "WF3.1" or "WF3.2" or "WF3.3") flowKeys.Add("other-exit");
                if (stage == "WF3.2") flowKeys.AddRange(["abandonment-exit", "progress-after-abandonment"]);
                foreach (var group in flowKeys)
                {
                    var id = $"{stage}:{group}";
                    var status = group == "observed-bypass" && !item.DailyComplete ? "missing" : dayStatus;
                    Population(id, scope, Day(DateOfObservation, group switch
                    {
                        "entered" => "stage-entry", "cancelled" => "cancelled-before-completion",
                        "observed-bypass" => "resolved-without-inspection", "unknown-route" => "route-unverified-at-resolution",
                        "reopened" => "reopened-after-observed-resolution", "other-exit" => "terminal-before-completion",
                        "abandonment-exit" => "abandonment-deadline", "progress-after-abandonment" => "observed-later-progression",
                        _ => group
                    }), grain, status,
                        new() { [group] = Count(item.Daily.GetValueOrDefault(group), status) });
                    rows.Add(Group(id, group));
                }
                if (stage is not ("WF1.1" or "WF2.2"))
                    rows.Add(Scalar(stage, "open-age-median", "میانهٔ سن کار باز", "hours", closing,
                        Reading(stockStatus == "missing" ? null : item.MedianOpenAgeHours is { } age ? decimal.Round(age, 6) : null, stockStatus == "available" &&
                            item.MedianOpenAgeHours is null ? "empty-eligible-population" : stockStatus), contributing: "open"));
                if (stage == "WF3.1")
                {
                    var mature = $"{stage}:mature-entry-cohort";
                    var eligible = item.Daily.GetValueOrDefault("mature-eligible");
                    var reached = item.Daily.GetValueOrDefault("mature-within-sla");
                    var status = item.SourceGap ? "missing" : "available";
                    Population(mature, scope, Day(DateOfObservation.AddDays(-1), "lead-created-with-24-hours-of-observation"),
                        "lead", status, new() { ["eligible"] = Count(eligible, status), ["within-sla"] = Count(reached, status) });
                    rows.Add(Scalar(stage, "entry-cohort-contact", "تماس در ۲۴ ساعت برای گروه ثبت", "percent", mature,
                        Reading(status == "missing" || eligible == 0 ? null : 100m * reached / eligible,
                            status == "available" && eligible == 0 ? "empty-eligible-population" : status),
                        numerator: "within-sla", denominator: "eligible"));
                }
            }
            var map = StageKpis[stage];
            rows.AddRange(map.Direct.SelectMany(kpi => Official(kpi).Select(id => new Row(id, "direct"))));
            rows.AddRange(map.Context.Concat(optional ? [] : new[] { workflowKpi }).Distinct(StringComparer.Ordinal)
                .SelectMany(kpi => Official(kpi).Select(id => new Row(id, "contextual"))));
            var evidence = rows.Where(row => row.Relation == "direct" && stage != "WF2.2" && !row.ResultId.Contains(':') &&
                _severity.GetValueOrDefault(row.ResultId) != "undefined" ||
                row.Relation == "supplementary" && row.ResultId == $"{stage}:elapsed-median" &&
                stage != "WF1.2" && stage != "WF1.3" && _severity.GetValueOrDefault(row.ResultId) != "undefined")
                .Select(row => row.ResultId).ToArray();
            var severities = evidence.Select(id => _severity[id]).ToArray();
            var health = severities.Length == 0 ? "undefined" : severities.Contains("critical") ? "critical" :
                severities.Contains("warning") ? "warning" : severities.All(s => s == "normal") ? "normal" : "unknown";
            var conditions = new { slow = item.Slow, hasOverdue = item.HasOverdue };
            var conditionRefs = optional ? Array.Empty<string>() : new[] { $"{stage}:elapsed-median", $"{closing}:overdue" };
            var conditionReasons = new List<string>();
            if (optional) conditionReasons.Add("criteria-not-applicable");
            else
            {
                if (item.Slow == true) conditionReasons.Add("median-above-stage-target");
                if (item.Slow is null) conditionReasons.Add("median-evaluation-unavailable");
                if (item.HasOverdue == true) conditionReasons.Add("confirmed-active-overdue");
                if (item.HasOverdue is null) conditionReasons.Add("active-overdue-unconfirmed");
                if (conditionReasons.Count == 0) conditionReasons.Add("median-within-target-and-no-active-overdue");
            }
            var conditionStatus = optional ? "not-applicable" : item.Slow is null && item.HasOverdue is null ? "missing" :
                item.Slow is null || item.HasOverdue is null || !item.StockComplete ? "partial" : "available";
            return new
            {
                id = stage, label = rule.Label, fromEvent = rule.FromEvent, toEvent = rule.ToEvent,
                participation = optional ? "optional" : stage is "WF2.2" or "WF2.3" ? "bypassable" : "required",
                applicability = "applicable",
                ownership = stage == "WF3.1" ? (object)new { kind = "unresolved", reason = "first-contact-ownership",
                    candidateScopeIds = new[] { "T_DIG", "T_ENT" } } : Owner(scope),
                availability = dayStatus == "missing" ? "missing" : dayStatus != "available" || !optional && !item.StockComplete ? "partial" : "available",
                health = new { severity = health, reasonCodes = new[] { health switch
                    { "undefined" => "no-applicable-primary-evaluations", "critical" => "critical-primary-evaluation",
                        "warning" => "warning-primary-evaluation", "normal" => "all-applicable-primary-evaluations-normal",
                        _ => "primary-evaluation-unavailable" } }, evidenceRefs = evidence },
                bottlenecks = new[] { new { scope = new { kind = "stage" }, outcome = item.Bottleneck,
                    period = optional ? null : Stock(DateOfObservation.AddDays(1), "end-of-business-day", TimeOnly.MinValue, "exclusive"),
                    coverage = Cover(conditionStatus), reasonCodes = conditionReasons, evidenceRefs = conditionRefs, conditions } },
                deadline = rule.SlaByPromise ? (object)new { kind = "order-promise" } :
                    rule.SlaHours is { } hours ? new { kind = "fixed-hours", hours } : (object)new { kind = "none" },
                rows, recordSelections = Array.Empty<object>()
            };
        }

        public IReadOnlyList<string> Official(string kpi)
        {
            if (_official.TryGetValue(kpi, out var cached)) return cached;
            if (!definitions.TryGetValue(kpi, out var definition) ||
                runs.SingleOrDefault(run => run.KpiId == kpi) is not { } run ||
                definition.Id != run.DefinitionId || run.SnapshotId != projection.Snapshot.Id)
                return _official[kpi] = [];
            var unit = definition.Unit switch
            {
                "%" => "percent", "ساعت" => "hours", "روز" => "days", "عدد" => "count",
                "هزار تومان" => "thousand-toman", "میلیون تومان" => "million-toman", _ => null
            };
            if (unit is null || definition.Dimension is not (null or "" or "city" or "channel" or "category")) return _official[kpi] = [];
            var date = DateOfObservation;
            var precision = Math.Clamp(definition.Precision ?? (unit == "count" ? 0 : 2), 0, 12);
            var threshold = definition.Rule == "threshold" && definition.Target is not null && definition.Warn is not null && definition.Crit is not null;
            var baseline = definition.Rule.StartsWith("dow_baseline:", StringComparison.Ordinal) &&
                decimal.TryParse(definition.Rule["dow_baseline:".Length..], CultureInfo.InvariantCulture, out _);
            object rule = threshold ? new { kind = "threshold", target = definition.Target, warning = definition.Warn, critical = definition.Crit } :
                baseline ? new { kind = "weekday-baseline", adverseDeviationPercent = decimal.Parse(definition.Rule["dow_baseline:".Length..], CultureInfo.InvariantCulture) } :
                (object)new { kind = "informational" };
            Definitions[kpi] = new { kind = "official", label = definition.Name, unit, precision,
                direction = definition.Direction == 1 ? "higher-is-better" : "lower-is-better", rule };
            var (basis, grain) = OfficialPopulations[kpi];
            object period = kpi is "K_WH_BACKLOG" or "K_CMP_BACKLOG" ? Stock(date, basis, new TimeOnly(22, 0), "inclusive") :
                kpi == "K_ENT_PIPELINE" ? Stock(date.AddDays(1), basis, TimeOnly.MinValue, "exclusive") :
                definition.Window == KpiWindow.Rolling7 ? Day(date, basis, 7, "rolling-seven-days") :
                definition.Window == KpiWindow.Rolling30 ? Day(date, basis, 30, "rolling-thirty-days") :
                definition.Window == KpiWindow.MonthToDate ? Day(date, basis, projection.MonthStarts.GetValueOrDefault(date, 1), "month-to-date") :
                Day(date, basis);
            var dimensions = string.IsNullOrEmpty(definition.Dimension) ? new string?[] { null } :
                run.Points.Select(point => point.Dimension).Where(dim => dim is not null).Distinct(StringComparer.Ordinal)
                    .OrderBy(dim => dim, StringComparer.Ordinal).ToArray();
            var ids = new List<string>();
            foreach (var dim in dimensions)
            {
                var id = dim is null ? kpi : $"{kpi}:{dim}";
                var point = run.Points.SingleOrDefault(point => point.Date == date && point.Dimension == dim);
                var value = point?.Status == "available" ? point.Value : null;
                var status = value is not null ? "available" : point?.Status == "data_unavailable" ||
                    run.Points.Any(p => p.Date == date && p.Status == "data_unavailable" && p.Dimension is null)
                    ? "missing" : "empty-eligible-population";
                var observation = Reading(value, status);
                var groups = new Dictionary<string, Measure>(StringComparer.Ordinal);
                object reading = new { kind = "scalar", observation };
                string? contributing = null;
                var groupStatus = status == "empty-eligible-population" ? "available" : status;
                if (cohorts.TryGetValue((kpi, dim), out var cohort))
                {
                    if (cohort.NumeratorGroup is { } numeratorGroup)
                    {
                        groups[numeratorGroup] = Count(cohort.Numerator, groupStatus);
                        groups["eligible"] = Count(cohort.Eligible, groupStatus);
                        groups[numeratorGroup == "within-sla" ? "late" : "other"] = Count(cohort.Eligible - cohort.Numerator, groupStatus);
                        groups["excluded"] = Count(cohort.Excluded, groupStatus);
                        reading = new { kind = "scalar", observation, numeratorGroupId = numeratorGroup, denominatorGroupId = "eligible" };
                    }
                    if (cohort.Details is { } details)
                    {
                        foreach (var (group, amount) in details)
                            groups[group] = Count(amount, groupStatus);
                        if (details.ContainsKey("contributing")) contributing = "contributing";
                        if (kpi == "K_SAL_CONV")
                        {
                            Population(id + ":orders", definition.EntityId, Day(date, "order-created"), "order", groupStatus,
                                new() { ["value"] = groups["orders"] });
                            Population(id + ":sessions", definition.EntityId, Day(date, "web-session-day"), "aggregate-input", groupStatus,
                                new() { ["value"] = groups["sessions"] });
                            groups.Clear();
                            reading = new { kind = "scalar", observation, inputs = new[] {
                                new { populationId = id + ":orders", groupId = "value", role = "numerator" },
                                new { populationId = id + ":sessions", groupId = "value", role = "denominator" }
                            } };
                        }
                        if (kpi == "K_DIG_CPL_7D")
                            reading = new { kind = "scalar", observation, inputs = new[] {
                                new { populationId = id, groupId = "spend-toman", role = "numerator" },
                                new { populationId = id, groupId = "marketing-leads", role = "denominator" }
                            } };
                    }
                }
                if (unit == "count")
                {
                    if (value is { } count && (count < 0 || count != decimal.Truncate(count)))
                        throw new InvalidDataException("A registered count must be a nonnegative integer.");
                    groups["value"] = observation;
                    reading = new { kind = "count", groupId = "value" };
                }
                var evaluation = new Dictionary<string, object?> { ["severity"] = "undefined" };
                if (threshold)
                {
                    evaluation["severity"] = value is null ? "unknown" :
                        definition.Direction * (value - definition.Crit) <= 0 ? "critical" :
                        definition.Direction * (value - definition.Warn) <= 0 ? "warning" : "normal";
                    if (value is { } actual) evaluation["targetDeviation"] = Deviation(actual, definition.Target!.Value);
                }
                else if (baseline)
                {
                    var prior = Enumerable.Range(1, 4).Select(week => date.AddDays(-7 * week))
                        .Where(day => !projection.OfficialHolidays.Contains(day))
                        .Select(day => run.Points.SingleOrDefault(point => point.Date == day && point.Dimension == dim))
                        .Where(point => point?.Status == "available" && point.Value is not null)
                        .Select(point => point!.Value!.Value).ToList();
                    var reference = prior.Count == 0 ? (decimal?)null : WorkflowReconstruction.Median(prior);
                    evaluation["baseline"] = reference;
                    evaluation["severity"] = value is not null && reference is > 0 && !projection.OfficialHolidays.Contains(date) ?
                        100 * definition.Direction * (reference - value) / reference >
                            decimal.Parse(definition.Rule["dow_baseline:".Length..], CultureInfo.InvariantCulture) ? "warning" : "normal" :
                        "unknown";
                }
                Population(id, definition.EntityId, period, grain, groupStatus,
                    groups, status == "missing" ? ["registered-result-unavailable"] : []);
                var result = new Dictionary<string, object> { ["metricId"] = kpi, ["populationId"] = id,
                    ["reading"] = reading, ["evaluation"] = evaluation };
                if (dim is not null) result["dimension"] = new { key = definition.Dimension, value = dim };
                if (contributing is not null) result["contributingGroupId"] = contributing;
                Results[id] = result;
                _availability[id] = status;
                _severity[id] = (string)evaluation["severity"]!;
                ids.Add(id);
            }
            return _official[kpi] = ids;
        }
    }
}
