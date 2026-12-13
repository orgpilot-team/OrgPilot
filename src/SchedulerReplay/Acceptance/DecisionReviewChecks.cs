using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class DecisionReviewChecks
{
    internal static void Run()
    {
        var passed = 0;
        var today = new DateOnly(2026, 11, 30);
        var criterion = new DecisionSuccessCriterion(
            new("target", "scope-A", 20, DecisionMetricComparison.AtLeast), 3,
            new("guardrail", "scope-A", 5, DecisionMetricComparison.AtMost));
        var card = new ReviewableDecisionCard("decision-A", 2, "scope-A", "card-revision-A2", "validator-receipt",
            "manager-A", "پیگیری سفارش‌ها", today.AddDays(2), criterion);
        var pending = new DecisionReviewState(card, DecisionReviewStatus.Pending);
        var confirm = new DecisionReviewCommand(Guid.NewGuid(), card.CardVersion, card.CardHash,
            DecisionReviewAction.Confirm, null);
        var allowed = new AuthorizedDecisionReview(card.DecisionId, card.ScopeId, "manager-A", confirm.Action, "proof-A");

        Check(Rejects(() => DecisionReview.Apply(pending, confirm, allowed with { ScopeId = "scope-B" }, today)) &&
            Rejects(() => DecisionReview.Apply(pending, confirm, allowed with { DecisionId = "decision-B" }, today)),
            "A review cannot reuse authorization for another decision or scope");
        Check(Rejects(() => DecisionReview.Apply(pending, confirm with { ExpectedCardVersion = 1 }, allowed, today)) &&
            Rejects(() => DecisionReview.Apply(pending, confirm with { ExpectedCardHash = "stale" }, allowed, today)),
            "Confirmation is bound to the exact validated card revision");

        var invalid = pending with { Card = card with { Criterion = criterion with { MeasurementDays = 6 } } };
        Check(Rejects(() => DecisionReview.Apply(invalid, confirm, allowed, today)) &&
            Rejects(() => DecisionReview.Apply(pending with { Card = card with { Deadline = null } }, confirm, allowed, today)),
            "Incomplete or incompatible success criteria and deadlines cannot be confirmed");

        var confirmed = DecisionReview.Apply(pending, confirm, allowed, today);
        Check(confirmed is { Status: DecisionReviewStatus.Confirmed, Receipt.ActorId: "manager-A" } &&
            DecisionReview.Apply(confirmed, confirm, allowed, today.AddDays(1)) == confirmed &&
            Rejects(() => DecisionReview.Apply(confirmed, confirm with { CommandId = Guid.NewGuid() }, allowed, today)),
            "An exact retry preserves the human review receipt and another command cannot confirm twice");

        var edit = confirm with { Action = DecisionReviewAction.Edit, EditRequest = "بازبینی معیار سنجش" };
        var edited = DecisionReview.Apply(pending, edit, allowed with { Action = edit.Action }, today);
        Check(edited.Status == DecisionReviewStatus.RevisionRequested && edited.Card == card && edited.Receipt?.Command == edit,
            "Editing records a revision request without changing or confirming the existing card");

        var reject = confirm with { Action = DecisionReviewAction.Reject };
        var rejected = DecisionReview.Apply(pending, reject, allowed with { Action = reject.Action }, today);
        Check(rejected.Status == DecisionReviewStatus.Rejected &&
            Rejects(() => DecisionReview.Apply(rejected, confirm, allowed, today)),
            "A rejected version cannot be reused to confirm or execute a decision");

        var org = new OrganizationRevision(
            [new("root", null, "senior"), new("unit-a", "root", "unit-manager"),
                new("unit-b", "root", "other-manager")],
            [new("team-a", "unit-a", "supervisor")],
            [new("senior", "root"), new("unit-manager", "unit-a"), new("other-manager", "unit-b"),
                new("supervisor", "team-a")], []);
        Check(DecisionFollowUpPolicy.ResolveAuthority(org, ["unit-a", "team-a"])?.ManagerId == "unit-manager" &&
            DecisionFollowUpPolicy.ResolveAuthority(org, ["team-a", "unit-b"])?.ManagerId == "senior" &&
            DecisionFollowUpPolicy.ResolveAuthority(org, ["team-a", "missing"]) is null,
            "The full affected set routes a same-unit decision and a cross-unit decision to different authorities");

        var now = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);
        var prepare = new DecisionTaskPlan(Guid.NewGuid(), "Release shift capacity", "team-a", "supervisor",
            now.AddHours(1), null, false);
        var apply = new DecisionTaskPlan(Guid.NewGuid(), "Publish updated roster", "unit-b", "other-manager",
            now.AddHours(2), prepare.Id, true);
        var plan = DecisionFollowUpPolicy.Schedule(org, ["team-a", "unit-b"], [prepare, apply], now);
        Check(plan.Length == 2 && plan.All(task => task.Status == FollowUpTaskStatus.Scheduled) &&
            !DecisionFollowUpPolicy.MayExecute(org, prepare, "unit-manager") &&
            DecisionFollowUpPolicy.MayExecute(org, prepare, "supervisor") &&
            Denied(() => DecisionFollowUpPolicy.Schedule(org, ["team-a", "unit-b"],
                [prepare with { PrerequisiteId = apply.Id, DueAt = apply.DueAt }, apply], now)),
            "Task plans enforce assignment and reject cyclic dependencies");

        var execute = new DecisionTaskUpdate(Guid.NewGuid(), FollowUpTaskStatus.Executed, now.AddMinutes(30), "roster");
        Check(Denied(() => DecisionFollowUpPolicy.Record(plan[1], execute, plan[0], "other-manager",
                now.AddHours(1))) &&
            Denied(() => DecisionFollowUpPolicy.Record(plan[0], execute, null, "supervisor", now)),
            "Execution requires both a completed prerequisite and an actual past execution time");

        plan[0] = DecisionFollowUpPolicy.Record(plan[0], execute, null, "supervisor", now.AddHours(1));
        Check(ReferenceEquals(plan[0], DecisionFollowUpPolicy.Record(plan[0], execute, null, "supervisor",
            now.AddHours(2))), "An identical execution retry preserves the original execution record");

        var realCard = card with { DecisionId = Guid.NewGuid().ToString(), ScopeId = "root" };
        var decision = new DecisionFollowUp(confirmed with { Card = realCard }, "senior", "org-v1",
            ["team-a", "unit-b"], plan);
        var executive = new DecisionActor("senior", "root", org, "org-v1", 1, today, now.AddHours(3));
        var supervisor = executive with { Id = "supervisor", ScopeId = "team-a" };
        Check(decision.MeasurementStartsAt is null &&
            DecisionFollowUpService.Project(executive, decision) is { IsAuthor: true, Tasks.Count: 2 } seniorItem &&
            seniorItem.Tasks[1] is { Overdue: true, PrerequisiteId: not null } &&
            DecisionFollowUpService.Project(supervisor, decision) is
                { IsAuthor: false, Action: null, AffectedScopes: null, Tasks.Count: 1 } &&
            DecisionFollowUpService.Project(executive with { Id = "unit-manager", ScopeId = "unit-a" }, decision) is null,
            "Senior worklist exposes the chain while other managers receive only authorized assignments");
        var dependent = executive with { Id = "other-manager", ScopeId = "unit-b" };
        var dependentView = DecisionFollowUpService.Project(dependent, decision);
        var waitingView = DecisionFollowUpService.Project(dependent, decision with
        {
            Tasks = [plan[0] with { History = [] }, plan[1]]
        });
        Check(DecisionFollowUpService.Project(supervisor, decision)?.Tasks.Single() is
            { PrerequisiteVisibility: "none", ExecutedAt: not null, ExecutionEvidenceRef: "roster", Overdue: false,
                ParentDecision: { ContentAvailability: "withheld", Action: null, ApproverId: null } } &&
            dependentView?.Tasks.Single() is { PrerequisiteVisibility: "withheld", PrerequisiteId: null,
                Prerequisite: null, WaitingForPrerequisite: false, Overdue: true } &&
            waitingView?.Tasks.Single() is { PrerequisiteVisibility: "withheld", WaitingForPrerequisite: true, Overdue: true },
            "Task execution evidence and overdue state are independent of absent and withheld prerequisites");
        var sameAssignee = decision with
        {
            Tasks = [plan[0], plan[1] with { Plan = apply with { ScopeId = "team-a", AssigneeId = "supervisor" } }]
        };
        Check(DecisionFollowUpService.Project(supervisor, sameAssignee)?.Tasks.Single(task => task.Id == apply.Id) is
                { PrerequisiteVisibility: "visible", Prerequisite: { Status: "Executed" }, WaitingForPrerequisite: false } &&
            DecisionFollowUpService.Project(executive, decision)?.Tasks.Single(task => task.Id == apply.Id) is
                { PrerequisiteVisibility: "visible", ParentDecision.ContentAvailability: "available" },
            "Prerequisite detail requires the existing right to see that task");

        var unitManager = executive with { Id = "unit-manager", ScopeId = "unit-a" };
        var managerPending = decision with
        {
            Review = pending with { Card = realCard }, AuthorId = unitManager.Id, Tasks = []
        };
        var revisionRequested = managerPending with { Review = edited with { Card = realCard } };
        var revisedCard = realCard with { CardVersion = realCard.CardVersion + 1, CardHash = "revised" };
        var revised = managerPending with { Review = pending with { Card = revisedCard } };
        Check(DecisionFollowUpService.Project(unitManager, managerPending) is { IsAuthor: true, CanReview: false } &&
            DecisionFollowUpService.Project(executive, managerPending) is { IsAuthor: false, CanReview: true } &&
            DecisionFollowUpService.Project(executive, managerPending with { AuthorId = executive.Id }) is
                { IsAuthor: true, CanReview: true },
            "Authorship and approval are independent and can belong to the same manager");
        Check(DecisionFollowUpService.Project(unitManager, revisionRequested) is { IsAuthor: true, CanRevise: true } &&
            DecisionFollowUpService.Project(unitManager, revised) is { IsAuthor: true, CardHash: "revised" } &&
            DecisionFollowUpService.Project(unitManager, decision with { AuthorId = unitManager.Id }) is
                { IsAuthor: true, Status: "Confirmed" } &&
            DecisionFollowUpService.Project(unitManager, revised with { Review = rejected with { Card = revisedCard } }) is
                { IsAuthor: true, Status: "Rejected" },
            "Authorship remains visible throughout the authorized decision lifecycle");
        var changedOrganization = org with { Teams = [new("team-a", "unit-b", "supervisor")] };
        Check(DecisionFollowUpService.Project(unitManager with
            { Organization = changedOrganization, OrganizationVersion = "org-v2" }, revised) is null &&
            DecisionFollowUpService.Project(executive with { OrganizationVersion = "org-v2" }, revised) is null,
            "A lost scope or organization revision cannot expand decision visibility");

        using var options = JsonDocument.Parse("""
            [{"option_id":"one","action_fa":"Same action"},{"option_id":"two","action_fa":"Same action"}]
            """);
        var sourceId = ReportDecisionProposal.AdoptionId("block/two", "exact-receipt");
        Check(ReportDecisionProposals.FindAdoptedOption(options.RootElement, "block", "exact-receipt", sourceId)
                ?.GetProperty("option_id").GetString() == "two" &&
            ReportDecisionProposals.FindAdoptedOption(options.RootElement, "other-block", "exact-receipt", sourceId) is null &&
            ReportDecisionProposals.FindAdoptedOption(options.RootElement, "block", "other-receipt", sourceId) is null,
            "The exact receipt and deterministic adoption ID identify the option even when action text matches");

        var close = new SignalDispositionCommand(Guid.NewGuid(), SignalDispositionAction.Close, null);
        var refer = new SignalDispositionCommand(Guid.NewGuid(), SignalDispositionAction.Refer, "supervisor");
        Check(SignalDispositionPolicy.Authorize(executive, "episode-a", "team-a", close) is
                { Action: SignalDispositionAction.Close, ActorId: "senior", RecipientId: null } &&
            SignalDispositionPolicy.Authorize(executive, "episode-a", "team-a", refer) is
                { Action: SignalDispositionAction.Refer, RecipientId: "supervisor", ScopeId: "team-a",
                    OrganizationVersion: "org-v1" },
            "Senior manager can record a close or scoped referral without changing signal ownership");
        Check(Unauthorized(() => SignalDispositionPolicy.Authorize(supervisor, "episode-a", "team-a", close)) &&
            Unauthorized(() => SignalDispositionPolicy.Authorize(executive, "episode-a", "team-a",
                refer with { RecipientId = "other-manager" })) &&
            Unauthorized(() => SignalDispositionPolicy.Authorize(executive, "episode-a", "missing", close)),
            "Signal disposition denies non-senior actors, cross-scope recipients and unknown scopes");
        Check(Denied(() => SignalDispositionPolicy.Authorize(executive, "episode-a", "team-a",
                close with { RecipientId = "supervisor" })) &&
            Denied(() => SignalDispositionPolicy.Authorize(executive, "episode-a", "team-a",
                refer with { RecipientId = null })) &&
            Denied(() => SignalDispositionPolicy.Authorize(executive, "episode-a", "team-a",
                close with { CommandId = Guid.Empty })),
            "Signal disposition rejects malformed commands");

        using var candidate = JsonDocument.Parse("""
            {"Items":[{"EpisodeIds":["episode-a"]}]}
            """);
        using var signalEvidence = JsonDocument.Parse("""
            {"Signals":[{"EpisodeId":"episode-a","Condition":{"ScopeId":"team-a","OwnerId":"supervisor"}},
                        {"EpisodeId":"episode-b","Condition":{"ScopeId":"unit-b"}}]}
            """);
        var canonical = new AgentCanonicalSource(new("result-a", 1, today,
            candidate.RootElement, signalEvidence.RootElement), new HashSet<string> { "team-a", "unit-b" });
        Check(SignalDispositionService.ResolveScope(canonical, "episode-a") == "team-a" &&
            SignalDispositionService.ResolveScope(canonical, "episode-b") is null &&
            SignalDispositionService.ResolveScope(canonical, "invented") is null &&
            SignalDispositionService.ResolveScope(canonical with { VisibleScopeIds = new HashSet<string> { "unit-b" } },
                "episode-a") is null,
            "Disposition scope must originate from a visible signal selected in the authorized canonical report");

        using var ambiguous = JsonDocument.Parse("""
            {"Signals":[{"EpisodeId":"episode-a","Condition":{"ScopeId":"team-a"}},
                        {"EpisodeId":"episode-a","Condition":{"ScopeId":"unit-b"}}]}
            """);
        Check(SignalDispositionService.ResolveScope(canonical with
            { Report = canonical.Report with { Evidence = ambiguous.RootElement } }, "episode-a") is null,
            "Ambiguous persisted signal references fail closed");

        var applyTime = now.AddMinutes(45);
        plan[1] = DecisionFollowUpPolicy.Record(plan[1], execute with { CommandId = Guid.NewGuid(), ExecutedAt = applyTime },
            plan[0], "other-manager", now.AddHours(1));
        Check(decision.MeasurementStartsAt == applyTime,
            "Effect measurement takes its timestamp from the designated actual execution");

        using var option = JsonDocument.Parse("""
            {"option_id":"option","action_fa":"تنظیم برنامهٔ شیفت","proposed_owner_entity_id":"team-a",
                "deadline_proposal":"2026-12-02","success_metric_proposal":{
                    "target_kpi_id":"target","target_entity_id":"team-a","target_value_ref":"metric-target",
                    "measurement_window_days":3,"comparison":"gte","guardrails":[{
                        "kpi_id":"guard","entity_id":"unit-a","limit_ref":null,"proposed_limit_value":4,"comparison":"lte"
                    }]
                }}
            """);
        var proofs = new Dictionary<string, AuthorizedReportMetric>
        {
            ["metric-target"] = new("metric-target", "team-a", "target", today,
                null, null, 8, "query", "definition", "count", null, "metric")
        };
        var pinnedDefinitions = new Dictionary<string, string> { ["target"] = "definition", ["guard"] = "guard-definition" };
        var proposal = ReportDecisionProposals.Project(option.RootElement, "block", "report", "validation",
            today, new HashSet<string> { "team-a", "unit-a" }, proofs, pinnedDefinitions);
        Check(proposal is { Criterion.Target.Value: 8, Criterion.Target.DefinitionId: "definition",
                Criterion.Guardrail.Value: 4, ValidationReceiptRef: "validation" }
            && proposal.RequiredScopes.SequenceEqual(["team-a", "unit-a"]) &&
            proposal.DecisionId != (proposal with { ValidationReceiptRef = "another-receipt" }).DecisionId,
            "A complete report option preserves its validation receipt, scope requirements and exact threshold");
        var view = ReportProposalView.FromProposal(proposal!);
        var otherProposal = ReportDecisionProposals.Project(option.RootElement, "other-block", "other-report",
            "other-validation", today, new HashSet<string> { "team-a", "unit-a" }, proofs, pinnedDefinitions);
        var otherView = ReportProposalView.FromProposal(otherProposal!);
        Check(view is { ReportId: "report", ReportVersionRef: null } && view.DecisionId == proposal!.DecisionId &&
            otherView is { ReportId: "other-report", ReportVersionRef: null } && view.Action == otherView.Action &&
            view.DecisionId != otherView.DecisionId,
            "Identical options from different reports retain separate adoption identities without inventing publication links");
        if (OpenApiWireChecks.Enabled)
        {
            Check(OpenApiWireChecks.Matches("DecisionWorkItem", DecisionFollowUpService.Project(unitManager, revised)) &&
                OpenApiWireChecks.Matches("DecisionWorkItem", DecisionFollowUpService.Project(supervisor, decision)) &&
                OpenApiWireChecks.Matches("ReportProposalView", view),
                "The decision and proposal projections conform to the generated wire contract");
        }
        Check(ReportDecisionProposals.Project(option.RootElement, "block", "report", "validation",
            today, new HashSet<string> { "team-a" }, proofs, pinnedDefinitions) is null &&
            ReportDecisionProposals.Project(option.RootElement, "block", "report", "validation",
                today.AddDays(3), new HashSet<string> { "team-a", "unit-a" }, proofs, pinnedDefinitions) is null,
            "A proposal with an unauthorized criterion or expired deadline stays outside the worklist");
        pinnedDefinitions["target"] = "incompatible-definition";
        Check(ReportDecisionProposals.Project(option.RootElement, "block", "report", "validation", today,
            new HashSet<string> { "team-a", "unit-a" }, proofs, pinnedDefinitions) is null,
            "A report option cannot use a number from a different pinned definition");

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        static bool Rejects(Func<DecisionReviewState> transition)
        {
            try
            {
                _ = transition();
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        static bool Denied(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        static bool Unauthorized(Action action)
        {
            try
            {
                action();
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        void Check(bool result, string name)
        {
            if (!result)
            {
                throw new InvalidDataException("Decision review check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }
}
