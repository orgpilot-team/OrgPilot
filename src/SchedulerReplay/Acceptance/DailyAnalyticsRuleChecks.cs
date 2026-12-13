using System.Text.Json;
using System.Text.Json.Serialization;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Signals;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class DailyAnalyticsRuleChecks
{
    public static int Run()
    {
        var organization = new ReportOrganization(new(
            [new("ORG", null, "M01"), new("U_SUP", "ORG", "M04")],
            [new("T_RSP", "U_SUP", "M09")],
            [new("M01", "ORG"), new("M04", "U_SUP"), new("M09", "T_RSP")], []));
        var checks = 0;
        var failures = 0;
        void Check(string name, bool passed)
        {
            checks++;
            if (passed)
            {
                return;
            }

            failures++;
            Console.Error.WriteLine($"FAIL: {name}");
        }

        var day = new DateOnly(2026, 9, 26);
        var definition = Definition("K_SUP_TICKETS", "U_SUP", "M04", "dow_baseline:35");
        SignalAssessment Trend(decimal value, int direction = -1, bool holiday = false) => SignalEngine.ObserveKpi(
            definition with
            {
                Direction = direction
            }, RunFor(definition, day,
                [.. Enumerable.Range(1, 4).Select(weeks => new KpiPoint(day.AddDays(-7 * weeks), null, 100)),
                 new(day, null, value)]), day, 5, holiday ? new HashSet<DateOnly> { day } : new HashSet<DateOnly>(),
            organization, []).Single();

        Check("R5 favorable decrease", Trend(55).Condition is null);
        Check("R5 adverse increase", Trend(140).Condition?.Deviation == 40);
        Check("R5 positive direction", Trend(65, 1).Condition is null && Trend(64, 1).Condition is not null);
        Check("R5 excludes equality", Trend(135).Condition is null);
        Check("R5 official holiday", !Trend(140, holiday: true).Observed);

        var threshold = Definition("K_RSP_BACKLOG", "T_RSP", "M09", "threshold");
        SignalAssessment Observe(decimal? value, string status = "available", int dayOfMonth = 8) =>
            SignalEngine.ObserveKpi(threshold, RunFor(threshold, day, [new(day, null, value, status)]),
                day, dayOfMonth, new HashSet<DateOnly>(), organization, []).Single();
        var critical = SignalEngine.Advance("critical", 2, organization, [Observe(150)], []);
        Check("first critical is new for team owner", critical.Recipients.Any(r => r.ManagerId == "M09" && r.Status == SignalStatus.New));
        Check("first critical escalates to direct manager", critical.Recipients.Any(r => r.ManagerId == "M04" && r.Status == SignalStatus.Escalated));
        var warning = SignalEngine.Advance("warning", 2, organization, [Observe(100)], []);
        var ongoing = SignalEngine.Advance("ongoing", 3, organization, [Observe(104)], warning.Episodes);
        var escalation = SignalEngine.Advance("escalation", 4, organization, [Observe(150)], ongoing.Episodes);
        Check("warning equality is inclusive", warning.Recipients.Single().Status == SignalStatus.New);
        Check("unchanged condition remains ongoing and suppressed", ongoing.Recipients.Single().Status == SignalStatus.Ongoing &&
            ongoing.Suppressions.Single().Reason == "unchanged");
        Check("warning to critical keeps episode and owner status", escalation.Episodes.Single().Id == warning.Episodes.Single().Id &&
            escalation.Recipients.Single(r => r.ManagerId == "M09").Status == SignalStatus.Ongoing);
        Check("escalation has all reasons and correct history", escalation.Escalations.Single().Reasons ==
            (EscalationReason.WarningDuration | EscalationReason.Critical | EscalationReason.Deterioration));
        var deteriorates = SignalEngine.Advance("worse", 3, organization, [Observe(120)], warning.Episodes);
        Check("20 percent deterioration escalates", deteriorates.Escalations.Single().Reasons == EscalationReason.Deterioration);
        var missing = SignalEngine.Advance("missing", 3, organization, [Observe(null, "data_unavailable")], warning.Episodes);
        var late = SignalEngine.Advance("late", 4, organization, [Observe(150)], missing.Episodes);
        Check("missing data preserves active episode without alerting", missing.Occurrences.Count == 0 &&
            missing.Episodes.Single().Id == warning.Episodes.Single().Id);
        Check("late recomputation alerts that day with existing episode", late.Escalations.Single().Reasons.HasFlag(EscalationReason.Critical) &&
            late.Episodes.Single().Id == warning.Episodes.Single().Id);
        var cured = SignalEngine.Advance("clear", 4, organization, [Observe(99)], warning.Episodes);
        Check("favorable recovery resolves the open episode", cured.Episodes.Count == 0);
        var monthRule = threshold with
        {
            Rule = "threshold_from_day8"
        };
        Check("monthly threshold opens on Jalali day 8",
            !SignalEngine.ObserveKpi(monthRule, RunFor(monthRule, day, [new(day, null, 160)]), day, 7,
                new HashSet<DateOnly>(), organization, []).Single().Observed &&
            SignalEngine.ObserveKpi(monthRule, RunFor(monthRule, day, [new(day, null, 160)]), day, 8,
                new HashSet<DateOnly>(), organization, []).Single().Condition is not null);

        var pinned = new PinnedVersions("org", "policy", "kpis", "config", "calendar", "priorities");
        var bootstrap = new DailySnapshot("bootstrap", 1, day, pinned, [], [], []);
        Check("initial load before the calendar does not generate a KPI signal",
            SignalEngine.ObserveReportKpi(threshold, RunFor(threshold, day, [new(day, null, 150)]), bootstrap,
                new Dictionary<DateOnly, int>(), new HashSet<DateOnly>(), organization, []).Count == 0);
        var snapshot = new DailySnapshot("test-snapshot", 67, day, pinned, [], [],
            [new("tickets", "missing", 66, day, "missing_source")]);
        var yesterday = day.AddDays(-1);
        var recoveredDefinition = threshold with
        {
            Dependencies = ["tickets"]
        };
        var recovered = SignalEngine.ObserveReportKpi(recoveredDefinition, RunFor(recoveredDefinition, day,
                [new(yesterday, null, 151), new(day, null, 90)]),
            snapshot with
            {
                Issues = [new("tickets", "late_arrival", 66, yesterday, "late_source_records")]
            },
            new Dictionary<DateOnly, int> { [yesterday] = 1, [day] = 2 }, new HashSet<DateOnly>(), organization, []);
        Check("recovered KPI alerts even when today's value is healthy", recovered.Single().Condition is
        { Evidence.ObservedOn: var observedOn, Severity: SignalSeverity.Critical } && observedOn == yesterday);
        var template = Observe(150).Condition!;
        var findings = Enumerable.Range(0, 8).Select(index => new SignalAssessment($"issue{index}",
            template with
            {
                Key = $"issue{index}",
                KpiId = $"kpi{index}",
                ExecutiveWarning = true,
                CauseReference = index < 2 ? "same-cause" : null
            }, true)).ToArray();
        var groupSignals = SignalEngine.Advance(snapshot.Id, 67, organization, findings, []);
        var reports = ReportEvidenceAssembler.Assemble("test-result", snapshot, organization,
            [new("M01", ["kpi7"])], new Dictionary<string, KpiDefinition>(), [], [], groupSignals, []);
        var executive = reports.Single(r => r.Candidate.Scope.ManagerId == "M01");
        var owner = reports.Single(r => r.Candidate.Scope.ManagerId == "M09");
        Check("organization warning for executive", groupSignals.Escalations.Any(e => e.ManagerId == "M01" &&
            e.Reasons.HasFlag(EscalationReason.WorkflowOrOrganization)));
        Check("co-causes combine only in executive report",
            executive.Candidate.Items.Concat(executive.Candidate.OpenItems).Count(i => i.EpisodeIds.Count == 2) == 1 &&
            owner.Candidate.Items.Concat(owner.Candidate.OpenItems).All(i => i.EpisodeIds.Count == 1));
        Check("cap is applied after grouping", reports.All(r => r.Candidate.Items.Count == 5) &&
            executive.Candidate.OpenItems.Count == 2);
        Check("pinned manager priority selects first item", executive.Candidate.Items[0].EpisodeIds.Single() ==
            groupSignals.Occurrences.Single(o => o.Condition.KpiId == "kpi7").EpisodeId);
        Check("data issues are separate from business signals", executive.Candidate.DataIssues.Single().Type == "missing" &&
            executive.Evidence.Signals.Count == 8);
        var again = ReportEvidenceAssembler.Assemble("test-result", snapshot, organization, [new("M01", ["kpi7"])],
            new Dictionary<string, KpiDefinition>(), [], [], SignalEngine.Advance(snapshot.Id, 67, organization, findings.Reverse(), []), []);
        Check("repeated pinned reports and evidence are byte-identical", IntakeFingerprint.Of(reports) == IntakeFingerprint.Of(again));

        var wireOptions = new JsonSerializerOptions
        {
            Converters = { new JsonStringEnumConverter<SignalStatus>(JsonNamingPolicy.CamelCase) }
        };
        var snapshotRef = new EvidenceSnapshot(snapshot.Id, "org", EvidenceProjectionVersion.Current);
        HomeSignalSource Source(InternalReport report) => new(day,
            JsonSerializer.SerializeToElement(report.Candidate, wireOptions),
            JsonSerializer.SerializeToElement(report.Evidence, wireOptions));
        var ownerFeed = HomeSignalProjection.Project(snapshotRef, "T_RSP", "M09",
            new HashSet<string> { "T_RSP" }, day, Source(owner), 3);
        Check("Home signal totals cover the uncapped authorized population",
            ownerFeed is { Coverage: "bounded", Counts: { Total: 8, New: 8 },
                Items: [{ Lifecycle: "new", Severity: "critical", Rank: 1 }, _, _] });
        var executiveFeed = HomeSignalProjection.Project(snapshotRef, "ORG", "M01",
            new HashSet<string> { "ORG", "U_SUP" }, day, Source(executive), 100);
        Check("Home analytical scope excludes an out-of-scope group completely",
            executiveFeed is { Coverage: "complete", Counts.Total: 0, Items.Count: 0 });
        var groupedSignals = groupSignals with
        {
            Occurrences = groupSignals.Occurrences.Select(occurrence => occurrence with
            {
                Condition = occurrence.Condition with { ScopeId = "U_SUP", OwnerId = "M04" }
            }).ToArray(),
            Suppressions = [new(executive.Candidate.Items[0].EpisodeIds.Single(), "M01", "unchanged")]
        };
        var grouped = ReportEvidenceAssembler.Assemble("test-grouped", snapshot, organization,
            [new("M01", ["kpi7"])], new Dictionary<string, KpiDefinition>(), [], [], groupedSignals, [])
            .Single(report => report.Candidate.Scope.ManagerId == "M01");
        var groupedFeed = HomeSignalProjection.Project(snapshotRef, "ORG", "M01",
            new HashSet<string> { "ORG", "U_SUP" }, day, Source(grouped), 100);
        Check("Home retains canonical grouping, recipient escalation and suppression",
            groupedFeed.Counts is { Total: 6, Escalated: 6 } &&
            groupedFeed.Items.All(item => item.OwnerId == "M04" && item.RecipientId == "M01") &&
            groupedFeed.Items.Single(item => item.Members.Count == 2) is { Reading: null, Unit: null } group &&
            group.Id == grouped.Candidate.Items.Concat(grouped.Candidate.OpenItems)
                .Single(item => item.EpisodeIds.Count == 2).Id);

        var withHistory = ReportEvidenceAssembler.Assemble("test-result", snapshot, organization, [],
            new Dictionary<string, KpiDefinition>(), [], [], groupSignals, [], decisionHistory:
            [
                new("local", day, "M09", owner.Candidate.Scope.EntityId, "previous action", "archive"),
                new("org", day, "M01", executive.Candidate.Scope.EntityId, "organization action", "archive"),
                new("future", day.AddDays(1), "M09", owner.Candidate.Scope.EntityId, "future action", "archive"),
            ]);
        Check("historical decisions obey the recipient scope and cutoff",
            withHistory.Single(report => report.Candidate.Scope.ManagerId == "M09").Evidence.DecisionHistory
                ?.Select(item => item.Id).SequenceEqual(["local"]) == true &&
            withHistory.Single(report => report.Candidate.Scope.ManagerId == "M01").Evidence.DecisionHistory
                ?.Select(item => item.Id).SequenceEqual(["local", "org"]) == true &&
            withHistory.All(report => report.Evidence.FollowUps.Count == 0));

        CheckWorkflow(day, snapshot, Check);
        Console.WriteLine($"Passed: {checks - failures}, Failed: {failures}, Skipped: 0");
        return failures == 0 ? 0 : 1;
    }

    private static void CheckWorkflow(DateOnly day, DailySnapshot snapshot, Action<string, bool> check)
    {
        CanonicalFact Fact(string source, DateOnly date, int row, object values) => new(source, $"key{row}", date,
            66, "baseline-v1", new("archive", 500), row, JsonSerializer.Serialize(values));
        var facts = new[]
        {
            Fact("orders", day, 1, new { order_id = "O1", created_at = "2026-09-26 12:00:00", promised_by = "2026-09-26 17:00:00" }),
            Fact("order_events", day, 2, new { order_id = "O1", at = "2026-09-26 13:00:00", @event = "paid" }),
            Fact("order_events", day, 3, new { order_id = "O1", at = "2026-09-26 15:30:00", @event = "handed_over" }),
            Fact("order_events", day, 4, new { order_id = "O1", at = "2026-09-26 17:00:00", @event = "delivered" }),
            Fact("tickets", day, 5, new { ticket_id = "T1", created_at = "2026-09-26 19:00:00", team_id = "T_RSP", category = "پیگیری سفارش", order_id = "O1" }),
            Fact("tickets", day, 6, new { ticket_id = "T2", created_at = "2026-09-26 08:00:00", team_id = "T_CMP" }),
            Fact("ticket_events", day, 7, new { ticket_id = "T2", at = "2026-09-26 16:01:00", @event = "first_response" }),
            Fact("crm_leads", day.AddDays(-14), 8, new { lead_id = "L1", created_at = "2026-09-12 07:00:00" }),
            Fact("crm_lead_events", day.AddDays(-14), 9, new { lead_id = "L1", at = "2026-09-12 09:00:00", @event = "first_contact" })
        };
        WorkflowStageRule Stage(string workflow, int stage, string start, string end, decimal? hours, bool promise = false) =>
            new(workflow, workflow, stage, "stage", start, end, hours, promise, hours, "T_RSP", "M09", "M01", "K");
        var stages = new[]
        {
            Stage("WF1", 1, "created_at", "paid", 1),
            Stage("WF1", 4, "handed_over", "delivered", null, true),
            Stage("WF1", 5, "delivered", "ticket پیگیری سفارش", null),
            Stage("WF2", 1, "created_at", "first_response", 8),
            Stage("WF3", 2, "first_contact", "qualified", 72)
        };
        var observations = WorkflowReconstruction.Rebuild(snapshot with
        {
            Facts = facts,
            Issues = []
        }, stages);
        check("WF1 exact one-hour boundary is inclusive", observations[0].WithinSla == 1 && observations[0].MedianHours == 1);
        check("WF1 promised delivery deadline is inclusive", observations[1].WithinSla == 1 && observations[1].SlaPopulation == 1);
        check("WF1 linked follow-up evidence", observations[2].MedianHours == 2 && observations[2].Sources.Any(r => r.Source == "tickets"));
        check("WF2 late first response records bottleneck", observations[3].WithinSla == 0 && observations[3].Slow);
        check("WF3 14-day abandoned lead leaves backlog", observations[4].Abandoned == 1 && observations[4].Backlog == 0 &&
            !observations[4].HasOverdue);
        var control = WorkflowControlObservations.Rebuild(snapshot with { Facts = facts, Issues = [] }, stages);
        check("Control Room includes equality without asserting payment stock completeness",
            control[0].WithinSla == 1 && control[0].Slow == false && control[0].HasOverdue is null);
        check("Control Room promise is inclusive", control[1].WithinSla == 1 && control[1].Eligible == 1);
        check("Control Room follow-up is optional and counts verified distinct orders",
            control[2].Completed == 1 && control[2].Daily.GetValueOrDefault("unique-orders") == 1 &&
            control[2].Bottleneck == "not-applicable");
        check("Control Room completed slow response detects a bottleneck",
            control[3].Slow == true && control[3].WithinSla == 0 && control[3].Bottleneck == "detected");
        check("Control Room abandoned lead is not active stock",
            control[4].Closing.GetValueOrDefault("abandoned") == 1 && control[4].Open == 0 &&
            control[4].HasOverdue == false);
        var controlMissing = WorkflowControlObservations.Rebuild(snapshot with { Facts = facts }, stages);
        check("Control Room missing source preserves unknown bottleneck",
            controlMissing[3].CurrentSourceGap && controlMissing[3].Slow is null &&
            controlMissing[3].HasOverdue is null && controlMissing[3].Bottleneck == "unknown");
        var incomplete = WorkflowReconstruction.Rebuild(snapshot with
        {
            Facts = facts
        }, stages);
        check("missing tickets block WF2 observations without fabricated zeros", incomplete[3].WithinSla is null &&
            incomplete[3].Completed is null && incomplete[3].Backlog is null);
    }

    private static KpiDefinition Definition(string id, string scope, string owner, string rule) =>
        new("def-" + id, id, scope, id, "number", -1, rule, 80, 100, 150, 2, null, owner, 0, "", "", [], KpiWindow.Day, "dictionary");

    private static KpiRun RunFor(KpiDefinition definition, DateOnly day, IReadOnlyList<KpiPoint> points) =>
        new("query-" + day.DayNumber, "snapshot", definition.Id, definition.KpiId, definition.Unit,
            definition.Precision, "projection", "", points, IntakeFingerprint.Of(points));
}
