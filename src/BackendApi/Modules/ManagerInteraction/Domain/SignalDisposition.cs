using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal enum SignalDispositionAction { Close, Refer }

internal sealed record SignalDispositionCommand(Guid CommandId, SignalDispositionAction Action,
    string? RecipientId);

internal sealed record SignalDispositionRecord(string EpisodeId, string ScopeId, string OrganizationVersion,
    Guid CommandId, SignalDispositionAction Action, string ActorId, string? RecipientId, DateTimeOffset RecordedAt);

internal static class SignalDispositionPolicy
{
    // The episode and scope must originate from a trusted persisted signal lookup.
    internal static SignalDispositionRecord Authorize(DecisionActor actor, string episodeId, string scopeId,
        SignalDispositionCommand command)
    {
        var organization = actor.Organization;
        var roots = organization.Units.Where(unit => unit.ParentId is null).ToArray();
        if (roots.Length != 1 || roots[0].Id != actor.ScopeId || roots[0].ManagerId != actor.Id ||
            !DecisionFollowUpPolicy.HasAssignment(organization, actor.Id, actor.ScopeId) ||
            !DecisionFollowUpPolicy.Covers(organization, actor.ScopeId, scopeId) ||
            !organization.Units.Any(unit => unit.Id == scopeId) &&
                !organization.Teams.Any(team => team.Id == scopeId))
        {
            throw new UnauthorizedAccessException();
        }

        if (command.CommandId == Guid.Empty || !DecisionFollowUpPolicy.HasText(episodeId, 500))
        {
            throw new InvalidOperationException("A disposition requires an episode and command identity.");
        }

        switch (command.Action)
        {
            case SignalDispositionAction.Close when command.RecipientId is null:
                break;
            case SignalDispositionAction.Refer when command.RecipientId is { } recipient:
                if (!organization.Managers.Any(manager => manager.Id == recipient &&
                    DecisionFollowUpPolicy.HasAssignment(organization, recipient, manager.ScopeId) &&
                    DecisionFollowUpPolicy.Covers(organization, manager.ScopeId, scopeId)))
                {
                    throw new UnauthorizedAccessException();
                }
                break;
            default:
                throw new InvalidOperationException("The disposition action or recipient is invalid.");
        }

        // This record represents human follow-up only; it cannot change the episode owner or detection state.
        return new(episodeId, scopeId, actor.OrganizationVersion, command.CommandId, command.Action,
            actor.Id, command.RecipientId, actor.Now);
    }
}
