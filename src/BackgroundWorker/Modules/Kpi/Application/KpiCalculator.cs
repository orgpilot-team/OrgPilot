using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Modules.Kpi;

public interface IKpiRegistry
{
    Task RegisterAsync(KpiDefinition definition, CancellationToken cancellationToken = default);
    Task<KpiDefinition> ReadAsync(string definitionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<KpiDefinition>> ReadManyAsync(string[] definitionIds, CancellationToken cancellationToken = default);
    Task SaveRunAsync(KpiRun run, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<KpiRun>> ReadRunsAsync(string snapshotId, CancellationToken cancellationToken);
}

public interface IKpiReadQuery
{
    Task<IReadOnlyList<KpiPoint>> ExecuteCandidateAsync(ProjectionData projection, KpiDefinition definition,
        CancellationToken cancellationToken = default);
}

public sealed class KpiCalculator(IKpiRegistry registry, IKpiVersionCatalog catalog, IKpiReadQuery query)
{
    public async Task<KpiRun> CalculateAsync(ProjectionData data, string definitionId,
        CancellationToken cancellationToken = default)
    {
        var definition = await registry.ReadAsync(definitionId, cancellationToken);
        var versions = data.Snapshot.Versions;
        var activeOverride = versions.ActiveConfiguration?.KpiVersions.Any(v =>
            v.KpiId == definition.KpiId && v.DefinitionId == definitionId) == true;
        if ((!activeOverride && definition.DictionaryHash != versions.KpiDictionary) ||
            versions.KpiVersions?.Any(v => v.KpiId == definition.KpiId && v.DefinitionId == definitionId) != true)
        {
            throw new InvalidDataException("KPI definition is not pinned by this snapshot.");
        }

        if (await catalog.FindEligibleAsync(definitionId, null, cancellationToken) is null)
        {
            throw new InvalidOperationException("KPI has no passing parity receipt.");
        }

        var raw = await query.ExecuteCandidateAsync(data, definition, cancellationToken);
        var run = KpiQuery.CreateRun(data, definition, raw);
        await registry.SaveRunAsync(run, cancellationToken);
        return run;
    }
}
