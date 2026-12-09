using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ConfigurationVersionReader(ConfigurationDbContext db) : IConfigurationVersionReader
{
    public Task<ActiveConfiguration> ResolveAsync(int businessDay, CancellationToken cancellationToken = default) =>
        ResolveAsync(businessDay, null, cancellationToken);

    internal async Task<ActiveConfiguration> ResolveAsync(int businessDay, string? replayId,
        CancellationToken cancellationToken)
    {
        var prefix = "replay:" + replayId + ":";
        var candidates = db.Candidates.AsNoTracking().Where(candidate =>
            candidate.Kind != CandidateKind.SharedVisualization && (replayId == null
            ? !candidate.CommandId.StartsWith("replay:") : candidate.CommandId.StartsWith(prefix)));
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

    // The initial revision is effective before any analytical publication. With no trusted
    // product business ordinal yet, only the uniquely completed genesis may be selected.
    // Once later product revisions exist, a trusted calendar is required; never pick a
    // future approved revision or use an analytical snapshot as a configuration clock.
    public async Task<ConfigurationCandidate?> ReadCurrentOrganizationAsync(int? trustedBusinessDay,
        CancellationToken cancellationToken)
    {
        if (trustedBusinessDay is < 1)
        {
            return null;
        }

        var incomplete = await db.Database.SqlQueryRaw<bool>("""
            SELECT EXISTS (SELECT 1 FROM configuration.first_install WHERE completed_at IS NULL) AS "Value"
            """).SingleAsync(cancellationToken);
        if (incomplete)
        {
            return null;
        }

        var approved = from c in db.Candidates.AsNoTracking()
                       join a in db.Approvals.AsNoTracking() on c.Id equals a.CandidateId
                       where c.Kind == CandidateKind.Organization && c.Key == "ORG" &&
                           !c.CommandId.StartsWith("replay:")
                       select c;
        string? candidateId;
        if (trustedBusinessDay is { } day)
        {
            var active = await ResolveAsync(day, cancellationToken);
            candidateId = References(active).OrganizationRevisionId;
        }
        else
        {
            var rows = await approved.Take(2).ToListAsync(cancellationToken);
            candidateId = rows is [{ CommandId: FirstInstallPlan.CommandId }] ? rows[0].Id : null;
        }

        if (candidateId is null)
        {
            return null;
        }

        var candidate = await new ConfigurationStore(db).ReadCandidateAsync(candidateId, cancellationToken);
        if (candidate.CommandId == FirstInstallPlan.CommandId &&
            !await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS (SELECT 1 FROM configuration.first_install
                    WHERE completed_at IS NOT NULL AND candidate_id = {candidateId}) AS "Value"
                """).SingleAsync(cancellationToken))
        {
            return null;
        }

        return candidate;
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
                if (c.CommandId.StartsWith(ProductKpiAvailabilityChange.Prefix, StringComparison.Ordinal))
                {
                    var availability = JsonSerializer.Deserialize<ProductKpiAvailabilityChange>(c.PayloadJson)
                        ?? throw new InvalidDataException("Invalid active KPI availability candidate.");
                    return new KpiVersionReference(availability.KpiId, availability.DefinitionVersion)
                        { ThresholdProof = availability.ThresholdProof, Disabled = availability.Disabled };
                }

                if (c.CommandId.StartsWith(ProductManagedKpiChange.Prefix, StringComparison.Ordinal))
                {
                    var managed = JsonSerializer.Deserialize<ProductManagedKpiChange>(c.PayloadJson)
                        ?? throw new InvalidDataException("Invalid active managed KPI candidate.");
                    return new KpiVersionReference(managed.KpiId, managed.DefinitionVersion)
                        { ThresholdProof = managed.ThresholdProof };
                }

                if (c.CommandId.StartsWith(ProductThresholdChange.CommandPrefix, StringComparison.Ordinal))
                {
                    var operational = JsonSerializer.Deserialize<ProductThresholdChange>(c.PayloadJson)
                        ?? throw new InvalidDataException("Invalid active operational threshold candidate.");
                    return new KpiVersionReference(operational.KpiId, operational.DefinitionVersion)
                    {
                        ThresholdProof = operational.ThresholdProof
                    };
                }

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
