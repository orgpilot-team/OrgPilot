using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ConfigurationVersionReader(ConfigurationDbContext db)
{
    public Task<ActiveConfiguration> ResolveAsync(int businessDay, CancellationToken cancellationToken = default) =>
        ResolveAsync(businessDay, null, cancellationToken);

    internal async Task<ActiveConfiguration> ResolveAsync(int businessDay, string? replayId,
        CancellationToken cancellationToken)
    {
        var prefix = "replay:" + replayId + ":";
        var candidates = db.Candidates.AsNoTracking().Where(candidate => replayId == null
            ? !candidate.CommandId.StartsWith("replay:") : candidate.CommandId.StartsWith(prefix));
        var rows = await (from c in candidates
                          join a in db.Approvals.AsNoTracking() on c.Id equals a.CandidateId
                          where c.EffectiveDay <= businessDay && a.ApprovedDay < businessDay
                          where !(from newer in candidates
                                  join approved in db.Approvals on newer.Id equals approved.CandidateId
                                  where newer.Kind == c.Kind && newer.Key == c.Key &&
                                      newer.EffectiveDay > c.EffectiveDay && newer.EffectiveDay <= businessDay &&
                                      approved.ApprovedDay < businessDay
                                  select newer.Id).Any()
                          select c).ToListAsync(cancellationToken);
        return Select(businessDay, rows.Select(row => row.ToCandidate()));
    }

    // Only approved candidates enter this selection. Keeping it pure also enables deterministic
    // regression checks without constructing an authorization provider or a product database.
    public static ActiveConfiguration Select(int businessDay, IEnumerable<ConfigurationCandidate> approvedCandidates)
    {
        var ordered = ActiveVersionSelection.Select(businessDay, approvedCandidates);
        return new(ConfigurationFingerprint.Of(ordered.Select(c => c.Id).ToArray()),
            businessDay, Array.AsReadOnly(ordered));
    }

    public static ConfigurationVersionReferences References(ActiveConfiguration active)
    {
        var kpis = active.Candidates.Where(c => c.Kind == CandidateKind.KpiDefinition)
            .Select(c =>
            {
                var change = JsonSerializer.Deserialize<KpiChange>(c.PayloadJson)
                    ?? throw new InvalidDataException("Invalid active KPI candidate.");
                return new KpiVersionReference(change.KpiId, change.DefinitionVersion);
            }).OrderBy(v => v.KpiId, StringComparer.Ordinal).ToArray();
        var priorities = active.Candidates.Where(c => c.Kind == CandidateKind.ManagerPriority)
            .Select(c => new ManagerPriorityVersionReference(c.Key, c.Id))
            .OrderBy(v => v.ManagerId, StringComparer.Ordinal).ToArray();
        return new(active.BusinessDay, active.Version,
            active.Candidates.SingleOrDefault(c => c.Kind == CandidateKind.Organization)?.Id,
            Array.AsReadOnly(kpis), Array.AsReadOnly(priorities),
            Array.AsReadOnly(active.Candidates.Select(c => c.Id).ToArray()));
    }
}
