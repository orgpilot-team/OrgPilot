using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Modules.Kpi;

public interface IKpiRegistry
{
    Task RegisterAsync(KpiDefinition definition, CancellationToken cancellationToken = default);
    Task<KpiDefinition> ReadAsync(string definitionId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<KpiDefinition>> ReadManyAsync(string[] definitionIds, CancellationToken cancellationToken = default);
    Task SaveRunAsync(KpiRun run, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<KpiRun>> ReadRunsAsync(string snapshotId, CancellationToken cancellationToken);
    Task<bool> HasReportQueryCheckAsync(KpiRun run, CancellationToken cancellationToken);
    Task<bool> RecordReportQueryCheckAsync(KpiRun run, CancellationToken cancellationToken);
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
        var run = await ComputeAsync(data, definitionId, cancellationToken);
        await registry.SaveRunAsync(run, cancellationToken);
        return run;
    }

    public async Task RecheckForReportAsync(ProjectionData data, KpiRun expected,
        CancellationToken cancellationToken)
    {
        if (expected.SnapshotId != data.Snapshot.Id || expected.ProjectionHash != data.Hash ||
            expected.ResultHash != IntakeFingerprint.Of(expected.Points))
        {
            throw new InvalidDataException("Report query does not match the pinned projection.");
        }

        if (await registry.HasReportQueryCheckAsync(expected, cancellationToken))
        {
            return;
        }

        var actual = await ComputeAsync(data, expected.DefinitionId, cancellationToken);
        if (actual.QueryId != expected.QueryId || actual.ResultHash != expected.ResultHash ||
            actual.KpiId != expected.KpiId || actual.Unit != expected.Unit ||
            actual.Precision != expected.Precision || actual.Sql != expected.Sql ||
            !actual.Points.SequenceEqual(expected.Points) ||
            !await registry.RecordReportQueryCheckAsync(actual, cancellationToken))
        {
            throw new InvalidDataException("Re-executed registered report query disagrees with the immutable result.");
        }
    }

    private async Task<KpiRun> ComputeAsync(ProjectionData data, string definitionId,
        CancellationToken cancellationToken)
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
        return KpiQuery.CreateRun(data, definition, raw);
    }
}
