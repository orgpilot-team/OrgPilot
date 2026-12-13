using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Acceptance;

internal static class HomeDecisionReadChecks
{
    internal static async Task RunAsync(string connection)
    {
        await using var database = NpgsqlDataSource.Create(connection);
        var options = new DbContextOptionsBuilder<ConfigurationDbContext>();
        ConfigurationDbContext.Configure(options, connection);
        await using var configuration = new ConfigurationDbContext(options.Options);
        var store = new PostgreSqlDecisionFollowUpStore(database);
        var service = new DecisionFollowUpService(store, new ManagerIdentityResolver([]),
            new ConfigurationVersionReader(configuration), new PostgreSqlKpiCatalog(connection),
            new ConfigurationBuilder().Build(), TimeProvider.System, new NoReportProposals());
        var org = new OrganizationRevision(
            [new("ORG", null, "senior"), new("unit", "ORG", "unit-manager"), new("other", "ORG", "other-manager")],
            [new("team", "unit", "supervisor")],
            [new("senior", "ORG"), new("unit-manager", "unit"), new("other-manager", "other"),
                new("supervisor", "team")], []);
        var today = new DateOnly(2026, 12, 12);
        var now = new DateTimeOffset(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);
        var author = new DecisionActor("unit-manager", "unit", org, "test-org", 1, today, now);
        var approver = author with { Id = "senior", ScopeId = "ORG" };
        var assignee = author with { Id = "supervisor", ScopeId = "team" };
        var unrelated = author with { Id = "other-manager", ScopeId = "other", OrganizationVersion = "another-org" };
        var metric = new DecisionMetricCriterion("KPI", "unit", 10, DecisionMetricComparison.AtLeast, "definition");
        var id = Guid.NewGuid();
        var card = new ReviewableDecisionCard(id.ToString(), 1, "ORG", "initial", "manual-validation/initial",
            approver.Id, "Recorded action", today.AddDays(1), new(metric, 3, metric));
        var state = new DecisionFollowUp(new(card, DecisionReviewStatus.Pending), author.Id, author.OrganizationVersion,
            ["unit", "other"], []);
        await SaveAsync(author, state);
        var review = new DecisionReviewCommand(Guid.NewGuid(), 1, card.CardHash, DecisionReviewAction.Edit, "Recorded edit");
        state = state with
        {
            Review = new(card, DecisionReviewStatus.RevisionRequested,
                new(review, approver.Id, "test-authorization", today, now))
        };
        await SaveAsync(approver, state);
        card = card with { CardVersion = 2, CardHash = "revised", ValidationReceiptRef = "manual-validation/revised" };
        state = state with { Review = new(card, DecisionReviewStatus.Pending) };
        await SaveAsync(author, state);
        var task = new DecisionTaskPlan(Guid.NewGuid(), "Recorded task", "team", assignee.Id, now.AddHours(1), null, true);
        var confirm = new DecisionReviewCommand(Guid.NewGuid(), 2, card.CardHash, DecisionReviewAction.Confirm, null);
        state = state with
        {
            Review = new(card, DecisionReviewStatus.Confirmed, new(confirm, approver.Id, "test-authorization", today, now)),
            Tasks = [new(task, [])]
        };
        await SaveAsync(approver, state);
        await SaveAsync(assignee, state with
        {
            Tasks = [new(task, [new(new(Guid.NewGuid(), FollowUpTaskStatus.InProgress, null, null), assignee.Id, now)])]
        });

        var checks = 0;
        var authorDetail = await DetailAsync(author);
        Check(authorDetail is
            { AuthorId: "unit-manager", CreatedAt: not null, Source.Type: "manual",
                Decision: { IsAuthor: true, AuthorId: "unit-manager", SourceType: "manual" },
                History: [{ Status: "Confirmed" }, { Status: "Pending" }, { Status: "RevisionRequested" }, { Revision: 1 }] },
            "Author sees the recorded creation date and review transitions without duplicate task events");
        Check(await DetailAsync(approver) is { Decision.IsAuthor: false, PlanCoverage: "complete", VisibleTaskCount: 1,
            HistoryCoverage: "complete", History.Count: 4 }, "Approver sees authorized decision history and task plan");
        var assigneeDetail = await DetailAsync(assignee);
        Check(assigneeDetail is { ContentAvailability: "withheld", HistoryCoverage: "withheld",
            Source.Availability: "withheld", AuthorId: null, Decision: { Action: null, AuthorId: null, SourceType: null },
            VisibleTaskCount: 1, History.Count: 0 },
            "Assignment-only views withhold parent decision content, identity, source and history");
        Check(await DetailAsync(unrelated) is null, "Unrelated managers cannot distinguish a hidden decision from absence");
        var operational = await service.ReadAsync(approver, default);
        Check(operational.Decisions.Single(decision => decision.Id == id) is
            { IsAuthor: false, AuthorId: "unit-manager", SourceType: "manual", HomeImpact: null, Status: "Confirmed",
                Tasks: [{ Status: "InProgress", AssigneeId: "supervisor" }] },
            "The regular worklist includes author identity and retains operational tasks without the Home impact opt-in");
        var assignmentOnly = await service.ReadAsync(assignee, default);
        Check(assignmentOnly.Decisions.Single(decision => decision.Id == id) is
            { AuthorId: null, SourceType: null, CardHash: null, Tasks: [{ CanUpdate: true }] },
            "The operational worklist supplies the permitted task to its assignee and withholds the parent identity and source");
        var receiptJob = "agent-" + new string('a', 64);
        Check(ProjectSource(author, $"{receiptJob}/validation/1") is { SourceType: "report" } &&
            ProjectSource(author, $"{receiptJob}/validation") is { SourceType: "document" } &&
            ProjectSource(approver, $"{receiptJob}/validation/1") is { SourceType: null } &&
            ProjectSource(approver, $"{receiptJob}/validation") is { SourceType: null } &&
            ProjectSource(author with { OrganizationVersion = "another-org" }, $"{receiptJob}/validation") is { SourceType: null },
            "Validated adoption types are visible to the authorized author");
        Check(ProjectSource(author, "unknown/validation") is { SourceType: null } &&
            ProjectSource(author, $"{receiptJob}/validation/writer") is { SourceType: null } &&
            ProjectSource(author, "manual-validation/mismatched-card") is { SourceType: null },
            "An unknown receipt format or a receipt for a different card leaves the decision source type null");
        if (OpenApiWireChecks.Enabled)
        {
            Check(OpenApiWireChecks.Matches("DecisionDetailsResponse", authorDetail) &&
                OpenApiWireChecks.Matches("DecisionDetailsResponse", assigneeDetail) &&
                OpenApiWireChecks.Matches("DecisionWorklist", operational),
                "Decision details and the regular worklist match the generated wire contract");
        }
        Console.WriteLine($"Passed: {checks}, Failed: 0, Skipped: 0");

        Task SaveAsync(DecisionActor actor, DecisionFollowUp version) =>
            store.UpdateAsync(id, Guid.NewGuid(), actor.Id, _ => version, default);
        Task<DecisionDetailsResponse?> DetailAsync(DecisionActor actor) =>
            service.ReadDetailsAsync(actor, id, (_, _, _, _) => throw new InvalidOperationException(), default);
        DecisionWorkItem? ProjectSource(DecisionActor actor, string receipt) => DecisionFollowUpService.Project(actor,
            state with { Review = state.Review with { Card = card with { ValidationReceiptRef = receipt } } });
        void Check(bool result, string title)
        {
            if (!result)
            {
                throw new InvalidOperationException(title);
            }
            checks++;
            Console.WriteLine($"PASS {title}");
        }
    }

    private sealed class NoReportProposals : IReportDecisionProposals
    {
        public Task<IReadOnlyList<ReportDecisionProposal>> ReadAsync(DecisionActor actor, CancellationToken token,
            bool includePublication = false) => Task.FromResult<IReadOnlyList<ReportDecisionProposal>>([]);
    }
}
