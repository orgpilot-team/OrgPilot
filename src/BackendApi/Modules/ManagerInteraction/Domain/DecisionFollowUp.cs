using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal enum FollowUpTaskStatus { Scheduled, InProgress, Executed }

internal sealed record DecisionTaskPlan(Guid Id, string Action, string ScopeId, string AssigneeId,
    DateTimeOffset DueAt, Guid? PrerequisiteId, bool StartsMeasurement);

internal sealed record DecisionTaskUpdate(Guid CommandId, FollowUpTaskStatus Status,
    DateTimeOffset? ExecutedAt, string? EvidenceReference);

internal sealed record DecisionTaskEvent(DecisionTaskUpdate Update, string ActorId, DateTimeOffset RecordedAt);

internal sealed record DecisionTaskState(DecisionTaskPlan Plan, IReadOnlyList<DecisionTaskEvent> History)
{
    public FollowUpTaskStatus Status => History.LastOrDefault()?.Update.Status ?? FollowUpTaskStatus.Scheduled;
}

internal sealed record DecisionFollowUp(DecisionReviewState Review, string AuthorId, string OrganizationVersion,
    IReadOnlyList<string> AffectedScopes, IReadOnlyList<DecisionTaskState> Tasks)
{
    public DateTimeOffset? MeasurementStartsAt => Tasks.SingleOrDefault(task => task.Plan.StartsMeasurement)
        ?.History.LastOrDefault()?.Update.ExecutedAt;
}

internal static class DecisionFollowUpPolicy
{
    internal static OrganizationUnit? ResolveAuthority(OrganizationRevision organization, IReadOnlyList<string> scopes)
    {
        if (scopes.Count is < 1 or > 50 || scopes.Distinct(StringComparer.Ordinal).Count() != scopes.Count)
        {
            return null;
        }

        var roots = organization.Units.Where(unit => unit.ParentId is null).ToArray();
        if (roots.Length != 1)
        {
            return null;
        }

        var units = scopes.Select(scope => organization.Teams.SingleOrDefault(team => team.Id == scope)?.UnitId ?? scope)
            .Distinct(StringComparer.Ordinal)
            .Select(scope => organization.Units.SingleOrDefault(unit => unit.Id == scope))
            .ToArray();
        if (units.Any(unit => unit is null))
        {
            return null;
        }

        return units.Length == 1 ? units[0] : roots[0];
    }

    internal static bool HasAssignment(OrganizationRevision organization, string actor, string scope) =>
        organization.Managers.Count(manager => manager.Id == actor) == 1 &&
        organization.Managers.Any(manager => manager.Id == actor && manager.ScopeId == scope) &&
        (organization.Units.Any(unit => unit.Id == scope && unit.ManagerId == actor) ||
         organization.Teams.Any(team => team.Id == scope && team.ManagerId == actor));

    internal static bool Covers(OrganizationRevision organization, string managerScope, string scope)
    {
        if (managerScope == scope)
        {
            return true;
        }

        var cursor = organization.Teams.SingleOrDefault(team => team.Id == scope)?.UnitId ?? scope;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (visited.Add(cursor) && organization.Units.SingleOrDefault(unit => unit.Id == cursor) is { } unit)
        {
            if (unit.Id == managerScope)
            {
                return true;
            }

            if (unit.ParentId is null)
            {
                return false;
            }

            cursor = unit.ParentId;
        }

        return false;
    }

    internal static bool MayExecute(OrganizationRevision organization, DecisionTaskPlan plan, string actor) =>
        actor == plan.AssigneeId && organization.Managers.Any(manager =>
            manager.Id == actor && HasAssignment(organization, actor, manager.ScopeId) &&
            Covers(organization, manager.ScopeId, plan.ScopeId));

    internal static DecisionTaskState[] Schedule(OrganizationRevision organization, IReadOnlyList<string> affectedScopes,
        IReadOnlyList<DecisionTaskPlan> tasks, DateTimeOffset now)
    {
        if (tasks.Count is < 1 or > 50 || tasks.Any(task => task is null) ||
            tasks.Select(task => task.Id).Distinct().Count() != tasks.Count ||
            tasks.Count(task => task.StartsMeasurement) != 1)
        {
            throw new InvalidOperationException("A task plan needs unique tasks and exactly one measurement action.");
        }

        var byId = tasks.ToDictionary(task => task.Id);
        foreach (var task in tasks)
        {
            if (task.Id == Guid.Empty || !HasText(task.Action, 1000) || task.DueAt <= now ||
                !affectedScopes.Any(scope => Covers(organization, scope, task.ScopeId)) ||
                !MayExecute(organization, task, task.AssigneeId))
            {
                throw new InvalidOperationException("Each task needs an authorized assignee, affected scope and future due time.");
            }

            var visited = new HashSet<Guid> { task.Id };
            var dependent = task;
            while (dependent.PrerequisiteId is { } prerequisite)
            {
                if (!visited.Add(prerequisite) || !byId.TryGetValue(prerequisite, out var preceding) ||
                    preceding.DueAt > dependent.DueAt)
                {
                    throw new InvalidOperationException("Task prerequisites must be acyclic and due before their dependents.");
                }

                dependent = preceding;
            }
        }

        return tasks.Select(task => new DecisionTaskState(task, [])).ToArray();
    }

    internal static DecisionTaskState Record(DecisionTaskState task, DecisionTaskUpdate update,
        DecisionTaskState? prerequisite, string actor, DateTimeOffset now)
    {
        if (task.History.SingleOrDefault(item => item.Update.CommandId == update.CommandId) is { } prior)
        {
            return prior.Update == update && prior.ActorId == actor
                ? task
                : throw new InvalidOperationException("The task command ID was already used with different input.");
        }

        var prerequisiteExecution = prerequisite?.History.LastOrDefault()?.Update.ExecutedAt;
        if (update.CommandId == Guid.Empty || task.Status == FollowUpTaskStatus.Executed ||
            update.Status == FollowUpTaskStatus.Scheduled || update.Status == task.Status ||
            task.Plan.PrerequisiteId is not null && prerequisiteExecution is null ||
            update.EvidenceReference is { } reference && !HasText(reference, 500))
        {
            throw new InvalidOperationException("The task transition or prerequisite is invalid.");
        }

        var valid = update.Status switch
        {
            FollowUpTaskStatus.InProgress => update.ExecutedAt is null && update.EvidenceReference is null,
            FollowUpTaskStatus.Executed => update.ExecutedAt is { } actual && actual <= now &&
                (prerequisiteExecution is null || actual >= prerequisiteExecution) && actual != default,
            _ => false
        };
        if (!valid)
        {
            throw new InvalidOperationException("Actual execution time is required and must respect the prerequisite.");
        }

        return task with { History = [.. task.History, new(update, actor, now)] };
    }

    internal static bool HasText(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum;
}
