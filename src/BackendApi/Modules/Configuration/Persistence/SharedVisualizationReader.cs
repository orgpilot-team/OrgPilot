using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed class SharedVisualizationReader(ConfigurationDbContext db) : ISharedVisualizationReader
{
    // Approval order is the explicit immutable predecessor chain, not a
    // lexicographic command ID or a wall clock. Forks fail closed.
    public async Task<(string Id, SharedVisualizationChange Change)?> LatestAsync(string kpiId, int day, CancellationToken token)
    {
        var rows = await (from c in db.Candidates.AsNoTracking()
                          join a in db.Approvals.AsNoTracking() on c.Id equals a.CandidateId
                          where c.Kind == CandidateKind.SharedVisualization && c.Key == kpiId &&
                            c.EffectiveDay <= day && a.ApprovedDay <= day
                          select c).ToListAsync(token);
        if (rows.Count == 0)
        {
            return null;
        }
        var entries = rows.Select(row =>
        {
            var candidate = row.ToCandidate();
            if (ConfigurationFingerprint.Of(candidate with {Id = ""}) != candidate.Id ||
                !candidate.CommandId.StartsWith(SharedVisualizationChange.Prefix, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Invalid shared visualization candidate identity.");
            }
            var change = JsonSerializer.Deserialize<SharedVisualizationChange>(candidate.PayloadJson)
                ?? throw new InvalidDataException("Missing shared visualization payload.");
            if (change.KpiId != kpiId || !SharedVisualizationChange.IsSupported(change.ChartType))
            {
                throw new InvalidDataException("Invalid shared visualization setting.");
            }
            return (Id:candidate.Id, Change:change);
        }).ToArray();
        var byId = entries.ToDictionary(v => v.Id, StringComparer.Ordinal);
        var parents = entries.Where(v => v.Change.BaseVersion is not null)
            .Select(v => v.Change.BaseVersion!).ToHashSet(StringComparer.Ordinal);
        var leaves = entries.Where(v => !parents.Contains(v.Id)).ToArray();
        if (leaves.Length != 1 || entries.Count(v => v.Change.BaseVersion is null) != 1 ||
            entries.Any(v => v.Change.BaseVersion is { } id && !byId.ContainsKey(id)))
        {
            throw new InvalidDataException("Shared visualization approval chain is inconsistent.");
        }
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var cursor = leaves[0];
        while (true)
        {
            if (!visited.Add(cursor.Id))
            {
                throw new InvalidDataException("Shared visualization approval cycle.");
            }
            if (cursor.Change.BaseVersion is not { } parent)
            {
                break;
            }
            cursor = byId[parent];
        }
        if (visited.Count != entries.Length)
        {
            throw new InvalidDataException("Shared visualization history is disconnected.");
        }
        return leaves[0];
    }

    public async Task<SharedVisualizationSetting> ReadAsync(string kpiId, string definitionId, string policyVersion,
        int day, bool useCurrent, CancellationToken token)
    {
        var latest = useCurrent ? await LatestAsync(kpiId, day, token) : null;
        return Resolve(kpiId, definitionId, policyVersion, latest);
    }

    internal static SharedVisualizationSetting Resolve(string kpiId, string definitionId, string policyVersion,
        (string Id, SharedVisualizationChange Change)? latest) =>
        latest is { } current && current.Change.DefinitionId == definitionId && current.Change.PolicyVersion == policyVersion
            ? new(kpiId, definitionId, current.Change.ChartType, current.Id, current.Id)
            : new(kpiId, definitionId, "line", null, latest?.Id);
}
