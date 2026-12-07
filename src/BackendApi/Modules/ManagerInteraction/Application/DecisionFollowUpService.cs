using System.Text.Json;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record DecisionDraft(Guid Id, string? Action, string[]? AffectedScopes, DateOnly Deadline,
    DecisionSuccessCriterion? Criterion, int? ExpectedCardVersion = null);

internal sealed record DecisionReviewRequest(DecisionReviewCommand? Review, DecisionTaskPlan[]? Tasks);

internal sealed record AdoptReportDecisionRequest(string? SourceRef, string[]? AffectedScopes);

internal sealed record ReportProposalView(string SourceRef, string Action, string[] RequiredScopes,
    DateOnly Deadline, DecisionSuccessCriterion Criterion);

internal sealed record DecisionWorkItem(Guid Id, string? Action, int? CardVersion, string? CardHash,
    string Status, string[]? AffectedScopes, DecisionSuccessCriterion? Criterion, DateOnly? Deadline,
    string? ApproverId, string? Feedback, bool CanReview, bool CanRevise, DateTimeOffset? MeasurementStartsAt,
    IReadOnlyList<DecisionTaskView> Tasks, DecisionEffectView? Effect = null);

internal sealed record DecisionEffectView(DateOnly EvaluatedThrough, string Status);

internal sealed record DecisionTaskView(Guid Id, string Action, string ScopeId, string AssigneeId, DateTimeOffset DueAt,
    Guid? PrerequisiteId, bool WaitingForPrerequisite, bool Overdue, string Status, bool CanUpdate,
    IReadOnlyList<DecisionTaskEvent> History);

internal sealed record DecisionWorklist(IReadOnlyList<DecisionWorkItem> Decisions, IReadOnlyList<string> VisibleScopes,
    IReadOnlyList<OrganizationManager> AssignableManagers, bool CanPropose, IReadOnlyList<ReportProposalView> Proposals);

internal sealed record DecisionActor(string Id, string ScopeId, OrganizationRevision Organization,
    string OrganizationVersion, int? BusinessDay, DateOnly Today, DateTimeOffset Now);

internal sealed class DecisionFollowUpService(PostgreSqlDecisionFollowUpStore store, IManagerIdentityResolver identities,
    ConfigurationVersionReader versions, IKpiVersionCatalog catalog, IConfiguration configuration, TimeProvider time,
    IReportDecisionProposals reportProposals)
{
    internal async Task<DecisionActor?> ResolveActorAsync(VerifiedLogin? login, CancellationToken cancellationToken)
    {
        if (await identities.ResolveAsync(login, cancellationToken) is not { } actor)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(configuration["DecisionFollowUp:TimeZone"] ?? "Asia/Tehran");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var day = configuration.GetValue<DateOnly?>("DecisionFollowUp:FirstBusinessDay") is { } first
            ? today.DayNumber - first.DayNumber + 1
            : (int?)null;
        var revision = await versions.ReadCurrentOrganizationAsync(day, cancellationToken);
        if (revision is null)
        {
            return null;
        }

        var organization = JsonSerializer.Deserialize<OrganizationRevision>(revision.PayloadJson)
            ?? throw new InvalidDataException("Missing approved organization.");
        var assignment = organization.Managers.FirstOrDefault(manager => manager.Id == actor.Id);
        return assignment is not null && DecisionFollowUpPolicy.HasAssignment(organization, actor.Id, assignment.ScopeId)
            ? new(actor.Id, assignment.ScopeId, organization, revision.Id, day, today, now)
            : null;
    }

    internal async Task<DecisionWorklist> ReadAsync(DecisionActor actor, CancellationToken cancellationToken)
    {
        var organization = actor.Organization;
        var visible = organization.Units.Select(unit => unit.Id).Concat(organization.Teams.Select(team => team.Id))
            .Where(scope => DecisionFollowUpPolicy.Covers(organization, actor.ScopeId, scope))
            .Order(StringComparer.Ordinal).ToArray();
        var decisions = await store.ReadAsync(actor.Id, visible, cancellationToken);
        var projected = decisions.Select(decision => (Decision: decision, View: Project(actor, decision))).ToArray();
        var keys = projected.Where(item => item.View?.MeasurementStartsAt is not null)
            .ToDictionary(item => item.View!.Id, item =>
            {
                var anchor = item.Decision.Tasks.Single(task => task.Plan.StartsMeasurement);
                return (item.Decision.Review.Card.ScopeId, anchor.History[^1].Update.CommandId.ToString());
            });
        var outcomes = await store.ReadEffectsAsync(keys, actor.Today.AddDays(-1), cancellationToken);
        var rows = projected.Select(item => item.View).OfType<DecisionWorkItem>()
            .Select(item => item with { Effect = outcomes.GetValueOrDefault(item.Id) }).ToArray();
        var existing = rows.Select(row => row.Id).ToHashSet();
        var proposals = actor.BusinessDay is > 0
            ? (await reportProposals.ReadAsync(actor, cancellationToken)).Where(item => !existing.Contains(item.DecisionId))
                .Select(item => new ReportProposalView(item.SourceRef, item.Action, item.RequiredScopes, item.Deadline,
                    item.Criterion)).ToArray()
            : [];
        return new(rows, visible, organization.Managers.Where(manager => visible.Contains(manager.ScopeId)).ToArray(),
            actor.BusinessDay is > 0, proposals);
    }

    internal async Task AdoptProposalAsync(DecisionActor actor, AdoptReportDecisionRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.BusinessDay is not > 0 || !DecisionFollowUpPolicy.HasText(request.SourceRef, 420) ||
            request.AffectedScopes is not { Length: >= 1 and <= 50 } scopes)
        {
            throw new InvalidOperationException("A report proposal requires a source and all affected scopes.");
        }

        var proposal = (await reportProposals.ReadAsync(actor, cancellationToken))
            .SingleOrDefault(item => item.SourceRef == request.SourceRef);
        if (proposal is null)
        {
            throw new UnauthorizedAccessException();
        }

        if (!proposal.RequiredScopes.All(required => scopes.Any(scope =>
            DecisionFollowUpPolicy.Covers(actor.Organization, scope, required))))
        {
            throw new InvalidOperationException("The affected scopes must include every scope referenced by the report.");
        }

        await ProposeAsync(actor, new(proposal.DecisionId, proposal.Action, scopes, proposal.Deadline, proposal.Criterion),
            cancellationToken, proposal.ValidationReceiptRef);
    }

    internal async Task ProposeAsync(DecisionActor actor, DecisionDraft draft, CancellationToken cancellationToken,
        string? reportValidation = null)
    {
        var organization = actor.Organization;
        if (draft.Id == Guid.Empty || draft.ExpectedCardVersion is < 1 or >= int.MaxValue ||
            !DecisionFollowUpPolicy.HasText(draft.Action, 2000) ||
            draft.Deadline < actor.Today || draft.AffectedScopes is not { } scopes ||
            DecisionFollowUpPolicy.ResolveAuthority(organization, scopes) is not { } authority ||
            !scopes.Any(scope => DecisionFollowUpPolicy.Covers(organization, actor.ScopeId, scope)) ||
            draft.Criterion is not { MeasurementDays: >= 3 and <= 5 } requested ||
            await PinCriteriaAsync(actor, scopes, requested, reportValidation is not null, cancellationToken)
                is not { } criterion)
        {
            throw new InvalidOperationException("The decision requires affected scopes and eligible target and guardrail criteria.");
        }

        var affected = scopes.Order(StringComparer.Ordinal).ToArray();
        var version = (draft.ExpectedCardVersion ?? 0) + 1;
        var draftContent = new
        {
            draft.Id, draft.Action, draft.Deadline, criterion, affected, actor.OrganizationVersion, version
        };
        var hash = reportValidation is null ? ConfigurationFingerprint.Of(draftContent) :
            ConfigurationFingerprint.Of(new { draftContent, reportValidation });
        var operation = new Guid(Convert.FromHexString(hash[..32]));
        var card = new ReviewableDecisionCard(draft.Id.ToString(), version, authority.Id, hash,
            reportValidation ?? $"manual-validation/{hash}", authority.ManagerId, draft.Action, draft.Deadline, criterion);
        await store.UpdateAsync(draft.Id, operation, actor.Id, current =>
        {
            if (current is not null && current.AuthorId != actor.Id)
            {
                throw new UnauthorizedAccessException();
            }

            if (current?.Review.Card.CardHash == hash)
            {
                return current;
            }

            if (current is null && draft.ExpectedCardVersion is not null ||
                current is not null && (current.Review.Status != DecisionReviewStatus.RevisionRequested ||
                    current.Review.Card.CardVersion != draft.ExpectedCardVersion ||
                    !current.AffectedScopes.SequenceEqual(affected, StringComparer.Ordinal)))
            {
                throw new InvalidOperationException("The expected decision revision is unavailable.");
            }

            return new(new(card, DecisionReviewStatus.Pending), actor.Id, actor.OrganizationVersion, affected, []);
        }, cancellationToken);
    }

    internal Task ReviewAsync(DecisionActor actor, Guid id, DecisionReviewRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Review is not { } command || request.Tasks is null ||
            command.EditRequest is { Length: > 2000 } || command.Action != DecisionReviewAction.Confirm &&
                request.Tasks.Length > 0)
        {
            throw new InvalidOperationException("The review data is invalid.");
        }

        return store.UpdateAsync(id, command.CommandId, actor.Id, current =>
        {
            if (current is null || !MayReview(actor, current))
            {
                throw new UnauthorizedAccessException();
            }

            var card = current.Review.Card;
            var transition = DecisionReview.Apply(current.Review, command,
                new(card.DecisionId, card.ScopeId, actor.Id, command.Action,
                    $"decision-review/{actor.OrganizationVersion}/{command.CommandId}"), actor.Today, actor.Now);
            if (transition == current.Review)
            {
                return current.Tasks.Select(task => task.Plan).SequenceEqual(request.Tasks)
                    ? current
                    : throw new InvalidOperationException("The recorded plan differs from the retry.");
            }

            var tasks = transition.Status == DecisionReviewStatus.Confirmed
                ? DecisionFollowUpPolicy.Schedule(actor.Organization, current.AffectedScopes, request.Tasks, actor.Now)
                : [];
            return current with { Review = transition, Tasks = tasks };
        }, cancellationToken);
    }

    internal Task RecordAsync(DecisionActor actor, Guid id, Guid taskId, DecisionTaskUpdate update,
        CancellationToken cancellationToken) =>
        store.UpdateAsync(id, update.CommandId, actor.Id, current =>
        {
            var task = current?.Tasks.SingleOrDefault(task => task.Plan.Id == taskId);
            if (current is null || task is null || !DecisionFollowUpPolicy.MayExecute(actor.Organization, task.Plan, actor.Id))
            {
                throw new UnauthorizedAccessException();
            }

            if (update.ExecutedAt is { } actual && actual <
                (current.Review.Receipt?.RecordedAt ?? DateTimeOffset.MaxValue))
            {
                throw new InvalidOperationException("Execution must occur after decision confirmation.");
            }

            var prerequisite = current.Tasks.SingleOrDefault(item => item.Plan.Id == task.Plan.PrerequisiteId);
            var next = DecisionFollowUpPolicy.Record(task, update, prerequisite, actor.Id, actor.Now);
            return next == task ? current : current with
            {
                Tasks = current.Tasks.Select(item => item.Plan.Id == taskId ? next : item).ToArray()
            };
        }, cancellationToken);

    private async Task<DecisionSuccessCriterion?> PinCriteriaAsync(DecisionActor actor, string[] scopes,
        DecisionSuccessCriterion criterion, bool requireReportRevision,
        CancellationToken cancellationToken)
    {
        if (actor.BusinessDay is not { } businessDay || criterion.Target is null || criterion.Guardrail is null)
        {
            return null;
        }

        var active = await versions.ResolveAsync(businessDay, cancellationToken);
        var references = ConfigurationVersionReader.References(active);
        var metrics = new List<DecisionMetricCriterion>(2);
        foreach (var metric in new[] { criterion.Target, criterion.Guardrail })
        {
            if (!DecisionFollowUpPolicy.HasText(metric.KpiId, 100) || !DecisionFollowUpPolicy.HasText(metric.EntityId, 100) ||
                !scopes.Any(scope => DecisionFollowUpPolicy.Covers(actor.Organization, scope, metric.EntityId)) ||
                references.KpiVersions.SingleOrDefault(kpi => kpi.KpiId == metric.KpiId) is not { } reference ||
                requireReportRevision && metric.DefinitionId != reference.DefinitionId ||
                await catalog.FindEligibleAsync(reference.DefinitionId, null, cancellationToken) is not { } definition ||
                definition.KpiId != metric.KpiId || definition.EntityId != metric.EntityId ||
                !Compatible(definition.Direction, metric.Comparison))
            {
                return null;
            }

            metrics.Add(metric with { DefinitionId = reference.DefinitionId });
        }

        DecisionComparisonPlan? comparison = null;
        if (criterion.ComparisonPlan is { } plan)
        {
            if (plan.Method is not ("workload" or "comparable") ||
                !DecisionFollowUpPolicy.HasText(plan.KpiId, 100) ||
                !DecisionFollowUpPolicy.HasText(plan.EntityId, 100) ||
                plan.KpiId == metrics[0].KpiId ||
                !DecisionFollowUpPolicy.Covers(actor.Organization, actor.ScopeId, plan.EntityId) ||
                !scopes.Any(scope => DecisionFollowUpPolicy.Covers(actor.Organization, scope, plan.EntityId)) ||
                (plan.Method == "workload" && plan.EntityId != metrics[0].EntityId) ||
                (plan.Method == "comparable" && (DecisionFollowUpPolicy.Covers(actor.Organization, plan.EntityId, metrics[0].EntityId) ||
                    DecisionFollowUpPolicy.Covers(actor.Organization, metrics[0].EntityId, plan.EntityId))) ||
                references.KpiVersions.SingleOrDefault(kpi => kpi.KpiId == plan.KpiId) is not { } reference ||
                requireReportRevision && plan.DefinitionId != reference.DefinitionId ||
                await catalog.FindEligibleAsync(reference.DefinitionId, null, cancellationToken) is not { } definition ||
                definition.KpiId != plan.KpiId || definition.EntityId != plan.EntityId)
            {
                return null;
            }

            comparison = plan with { DefinitionId = reference.DefinitionId };
        }

        return new(metrics[0], criterion.MeasurementDays, metrics[1], comparison);
    }

    private static bool Compatible(int direction, DecisionMetricComparison comparison) => direction switch
    {
        1 => comparison is DecisionMetricComparison.AtLeast or DecisionMetricComparison.GreaterThan,
        -1 => comparison is DecisionMetricComparison.AtMost or DecisionMetricComparison.LessThan,
        _ => false
    };

    private static bool MayReview(DecisionActor actor, DecisionFollowUp decision) =>
        actor.OrganizationVersion == decision.OrganizationVersion &&
        DecisionFollowUpPolicy.ResolveAuthority(actor.Organization, decision.AffectedScopes) is { } authority &&
        authority.Id == decision.Review.Card.ScopeId && authority.ManagerId == actor.Id;

    internal static DecisionWorkItem? Project(DecisionActor actor, DecisionFollowUp decision)
    {
        var organization = actor.Organization;
        var review = decision.Review;
        var mayReview = MayReview(actor, decision);
        var seesFull = mayReview || review.Status == DecisionReviewStatus.Confirmed &&
            DecisionFollowUpPolicy.ResolveAuthority(organization, decision.AffectedScopes)?.ManagerId == actor.Id;
        var author = decision.AuthorId == actor.Id &&
            decision.AffectedScopes.Any(scope => DecisionFollowUpPolicy.Covers(organization, actor.ScopeId, scope));
        var tasks = decision.Tasks.Where(task => seesFull ||
                DecisionFollowUpPolicy.MayExecute(organization, task.Plan, actor.Id))
            .Select(task =>
            {
                var plan = task.Plan;
                var waiting = plan.PrerequisiteId is { } prior && !decision.Tasks.Any(item =>
                    item.Plan.Id == prior && item.Status == FollowUpTaskStatus.Executed);
                return new DecisionTaskView(plan.Id, plan.Action, plan.ScopeId, plan.AssigneeId, plan.DueAt,
                    seesFull ? plan.PrerequisiteId : null, waiting,
                    task.Status != FollowUpTaskStatus.Executed && actor.Now > plan.DueAt,
                    task.Status.ToString(), DecisionFollowUpPolicy.MayExecute(organization, plan, actor.Id), task.History);
            }).ToArray();
        if (!seesFull && !author && tasks.Length == 0)
        {
            return null;
        }

        var full = seesFull || author;
        return new(Guid.Parse(review.Card.DecisionId), full ? review.Card.ActionDraft : null,
            full ? review.Card.CardVersion : null, full ? review.Card.CardHash : null, review.Status.ToString(),
            full ? decision.AffectedScopes.ToArray() : null, full ? review.Card.Criterion : null,
            full ? review.Card.Deadline : null, seesFull ? review.Receipt?.ActorId : null,
            full ? review.Receipt?.Command.EditRequest : null, mayReview && review.Status == DecisionReviewStatus.Pending,
            author && review.Status == DecisionReviewStatus.RevisionRequested,
            seesFull ? decision.MeasurementStartsAt : null, tasks);
    }
}
