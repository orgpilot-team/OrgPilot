using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record PriorityPreviewRequest(Guid CommandId, string[]? OrderedKpiIds);
internal sealed record PriorityConfirmRequest(string? CandidateId, bool Confirmed);
internal sealed record PriorityPreview(string CandidateId, string[] OrderedKpiIds, int EffectiveDay,
    string OrganizationVersion, string? BasePriorityId);

// The first two fields remain compatible with the existing Worker ManagerPriority reader.
// Extra immutable fields bind the product confirmation to its exact organization and base.
internal sealed record ProductPriorityPayload(string ManagerId, string[] OrderedKpiIds,
    string OrganizationVersion, string? BasePriorityId, string PolicyVersion);

internal sealed class ProductPriorityService(ConfigurationDbContext db, IConfigurationStore store,
    ConfigurationValidator validator, ConfigurationVersionReader versions,
    CurrentConfigurationAuthorization authorization, AccessPolicy policy, ProductKpiScopeReader scopes,
    IConfiguration configuration, TimeProvider time)
{
    private const string CommandPrefix = "product:priority:";

    internal async Task<PriorityPreview> PreviewAsync(VerifiedLogin? login, PriorityPreviewRequest request,
        CancellationToken cancellationToken)
    {
        var day = BusinessDay();
        var access = await RequireAccessAsync(login, day, cancellationToken);
        if (request.CommandId == Guid.Empty || request.OrderedKpiIds is not { Length: >= 1 and <= 100 } ordered ||
            ordered.Any(id => !ValidIdentifier(id)) || ordered.Distinct(StringComparer.Ordinal).Count() != ordered.Length)
        {
            throw new InvalidOperationException("Invalid personal priority proposal.");
        }

        await ValidateScopesAsync(access, ordered, day, cancellationToken);
        var active = await versions.ResolveAsync(day, cancellationToken);
        var payload = new ProductPriorityPayload(access.Actor.Id, ordered, access.OrganizationVersion,
            PriorityId(active, access.Actor.Id), EvidenceProjectionVersion.Current);
        var commandId = CommandPrefix + access.Actor.Id + ":" + request.CommandId.ToString("N");
        var service = CreateService(login, day, access.OrganizationVersion, commandId);
        var candidate = await service.SubmitValidatedAsync(CandidateKind.ManagerPriority, access.Actor.Id,
            day, access.Actor.Id, commandId, payload, cancellationToken);
        return new(candidate.Id, ordered, candidate.EffectiveDay, payload.OrganizationVersion, payload.BasePriorityId);
    }

    internal async Task ConfirmAsync(VerifiedLogin? login, PriorityConfirmRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.Confirmed || request.CandidateId is not { Length: 64 } id ||
            !id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
        {
            throw new ArgumentException("Explicit confirmation of an exact proposal is required.");
        }

        var day = BusinessDay();
        // Both the active base and the scheduled next-day revision are checked in
        // the same serializable transaction as approval. Concurrent confirmations
        // of different proposals cannot silently replace each other.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,
            cancellationToken);
        var access = await RequireAccessAsync(login, day, cancellationToken);
        var owned = await db.Candidates.AsNoTracking().AnyAsync(row => row.Id == id &&
            row.ActorId == access.Actor.Id && row.Key == access.Actor.Id &&
            row.Kind == CandidateKind.ManagerPriority && row.CommandId.StartsWith(CommandPrefix),
            cancellationToken);
        if (!owned)
        {
            throw new UnauthorizedAccessException("Personal priority proposal is not accessible.");
        }

        var candidate = await store.ReadCandidateAsync(id, cancellationToken);
        var payload = JsonSerializer.Deserialize<ProductPriorityPayload>(candidate.PayloadJson)
            ?? throw new InvalidDataException("Missing personal priority payload.");
        var active = await versions.ResolveAsync(day, cancellationToken);
        var next = await versions.ResolveAsync(day + 1, cancellationToken);
        var currentId = PriorityId(active, access.Actor.Id);
        var nextId = PriorityId(next, access.Actor.Id);
        if (candidate.SubmittedDay != day || payload.ManagerId != access.Actor.Id ||
            payload.OrganizationVersion != access.OrganizationVersion ||
            payload.PolicyVersion != EvidenceProjectionVersion.Current ||
            payload.BasePriorityId != currentId || (nextId != currentId && nextId != candidate.Id) ||
            next.Candidates.SingleOrDefault(row => row.Kind == CandidateKind.Organization)?.Id !=
                access.OrganizationVersion)
        {
            throw new InvalidOperationException("Personal priority proposal is stale.");
        }

        await ValidateScopesAsync(access, payload.OrderedKpiIds, day, cancellationToken);
        var scheduledKpis = ConfigurationVersionReader.References(next).KpiVersions;
        if (payload.OrderedKpiIds.Any(id => scheduledKpis.Any(v => v.KpiId == id && v.Disabled) ||
            id.StartsWith("P_", StringComparison.Ordinal) && !scheduledKpis.Any(v => v.KpiId == id && !v.Disabled)))
            throw new InvalidOperationException("KPI is scheduled to be unavailable.");
        var scheduledScopes = await scopes.ReadAsync(payload.OrderedKpiIds, cancellationToken, scheduledKpis);
        if (payload.OrderedKpiIds.Any(id => !scheduledScopes.TryGetValue(id, out var entities) ||
            entities.Length != 1 || !policy.CanConfigureOperationalScope(access.Actor, access.Organization, entities[0])))
            throw new InvalidOperationException("KPI priority is outside the next-day scope.");
        var service = CreateService(login, day, access.OrganizationVersion, candidate.CommandId);
        await service.ApproveAsync(candidate.Id, access.Actor.Id, day, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private int BusinessDay()
    {
        var day = ProductBusinessCalendar.Resolve(configuration, time).Day;
        return day is > 0 and < int.MaxValue
            ? day.Value : throw new InvalidOperationException("Product business calendar is unavailable.");
    }

    private async Task<CurrentPriorityAccess> RequireAccessAsync(VerifiedLogin? login, int day,
        CancellationToken cancellationToken) =>
        await authorization.ResolvePriorityAsync(login, day, cancellationToken)
            ?? throw new UnauthorizedAccessException("Current manager identity is required.");

    private async Task ValidateScopesAsync(CurrentPriorityAccess access, string[] ordered, int day,
        CancellationToken cancellationToken)
    {
        var active = await versions.ResolveAsync(day, cancellationToken);
        var pinned = ConfigurationVersionReader.References(active).KpiVersions;
        var registered = await scopes.ReadAsync(ordered, cancellationToken, pinned);
        if (ordered.Any(id => pinned.Any(v => v.KpiId == id && v.Disabled) ||
            id.StartsWith("P_", StringComparison.Ordinal) && !pinned.Any(v => v.KpiId == id && !v.Disabled)))
            throw new InvalidOperationException("KPI priority requires an enabled applicable registration.");
        foreach (var kpi in ordered)
        {
            if (!registered.TryGetValue(kpi, out var entities) || entities.Length != 1)
            {
                throw new InvalidOperationException("Personal priority KPI is unavailable or ambiguous.");
            }

            if (!policy.CanConfigureOperationalScope(access.Actor, access.Organization, entities[0]))
            {
                throw new UnauthorizedAccessException("Personal priority KPI is outside the manager scope.");
            }
        }
    }

    private ConfigurationService CreateService(VerifiedLogin? login, int day, string organizationVersion,
        string commandId) => new(store, authorization.PriorityAuthorityFor(login, day, organizationVersion, commandId),
            validator);

    private static string? PriorityId(ActiveConfiguration active, string managerId) =>
        active.Candidates.SingleOrDefault(row => row.Kind == CandidateKind.ManagerPriority &&
            row.Key == managerId)?.Id;

    private static bool ValidIdentifier(string? value) => value is { Length: >= 1 and <= 100 } &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');
}
