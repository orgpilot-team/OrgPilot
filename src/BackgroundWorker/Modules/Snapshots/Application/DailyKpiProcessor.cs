using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackgroundWorker.Modules.Snapshots;

public sealed record PreparedKpiDay(ProjectionData Projection, IReadOnlyList<KpiDefinition> Baseline);

public interface ISnapshotStore
{
    Task SaveAsync(DailySnapshot snapshot, CancellationToken cancellationToken = default);
    Task<DailySnapshot> ReadAsync(string id, CancellationToken cancellationToken = default);
    Task<SnapshotReference> ReadReferenceAsync(string id, CancellationToken cancellationToken = default);
}

/// <summary>Prepares daily snapshots and calculates or replays their pinned KPI definitions.</summary>
public sealed class DailyKpiProcessor(IngestionCoordinator intake, IIngestionBatchStore batches,
    ISnapshotStore snapshots, IKpiRegistry registry, KpiCalculator calculator, IProtectedFileArchive archive)
{
    public async Task<PreparedKpiDay> PrepareAsync(string dataDirectory, int reportDay, DateOnly cutoff,
        ConfigurationVersionReferences active, CancellationToken cancellationToken = default)
    {
        var history = new List<IngestionBatch>();
        for (var day = 0; day < reportDay; day++)
        {
            history.Add(await IngestAsync(dataDirectory, day, cutoff, cancellationToken));
        }

        return await PrepareAsync(dataDirectory, reportDay, cutoff, active, history, cancellationToken);
    }

    public async Task<IngestionBatch> IngestAsync(string dataDirectory, int dropDay, DateOnly cutoff,
        CancellationToken cancellationToken = default)
    {
        var batch = await intake.ReadAsync(dataDirectory, dropDay, cutoff, cancellationToken);
        await batches.SaveAsync(batch, cancellationToken);
        return batch;
    }

    public async Task<PreparedKpiDay> PrepareAsync(string dataDirectory, int reportDay, DateOnly cutoff,
        ConfigurationVersionReferences active, IReadOnlyList<IngestionBatch> history,
        CancellationToken cancellationToken = default)
    {
        var sources = await SnapshotInputReferences.PinAsync(dataDirectory, archive, cancellationToken);
        return await PrepareAsync(sources, reportDay, cutoff, active, history, null, cancellationToken);
    }

    public async Task<PreparedKpiDay> PrepareAsync(SnapshotInputReferences sources, int reportDay, DateOnly cutoff,
        ConfigurationVersionReferences active, IReadOnlyList<IngestionBatch> history, int? baselineOrganizationDay,
        CancellationToken cancellationToken)
    {
        var definitions = await KpiDefinitionReader.ReadAsync(archive, sources.KpiDictionary, cancellationToken);
        foreach (var definition in definitions)
        {
            await registry.RegisterAsync(definition, cancellationToken);
        }

        var pins = SnapshotVersionPinning.Create(reportDay, sources, definitions, active) with
        {
            BaselineOrganizationDay = baselineOrganizationDay
        };
        var snapshot = SnapshotBuilder.Build(reportDay, cutoff, pins, history);
        await snapshots.SaveAsync(snapshot, cancellationToken);
        var restored = await snapshots.ReadAsync(snapshot.Id, cancellationToken);
        if (IntakeFingerprint.Of(restored) != IntakeFingerprint.Of(snapshot))
        {
            throw new InvalidDataException("Persisted snapshot differs from its canonical input.");
        }

        return new(await ProjectAsync(restored, cancellationToken), definitions);
    }

    // Explicit product entrypoint. Never import the evaluation baseline or
    // synthesize parity receipts. The trusted caller resolves approved versions.
    public async Task<PreparedKpiDay> PrepareProductAsync(string dataDirectory, int reportDay, DateOnly cutoff,
        ConfigurationVersionReferences active, CancellationToken cancellationToken = default)
    {
        var history = new List<IngestionBatch>();
        for (var day = 0; day < reportDay; day++)
        {
            history.Add(await IngestAsync(dataDirectory, day, cutoff, cancellationToken));
        }
        var sources = await SnapshotInputReferences.PinProductAsync(dataDirectory, archive, active, cancellationToken);
        return await PrepareProductAsync(sources, reportDay, cutoff, active, history, cancellationToken);
    }

    public async Task<PreparedKpiDay> PrepareProductAsync(SnapshotInputReferences sources, int reportDay,
        DateOnly cutoff, ConfigurationVersionReferences active, IReadOnlyList<IngestionBatch> history,
        CancellationToken cancellationToken = default)
    {
        if (active.OrganizationRevisionId is null)
        {
            throw new InvalidDataException("Product registration requires an approved organization.");
        }
        // Restore every enabled registration before pinning; do not silently
        // substitute a dictionary definition when a version is missing.
        foreach (var version in active.KpiVersions.Where(v => !v.Disabled))
        {
            var definition = await registry.ReadAsync(version.DefinitionId, cancellationToken);
            if (definition.KpiId != version.KpiId)
            {
                throw new InvalidDataException("Product definition differs from its approved identity.");
            }
        }
        var snapshot = SnapshotBuilder.Build(reportDay, cutoff,
            SnapshotVersionPinning.CreateProduct(reportDay, sources, active), history);
        await snapshots.SaveAsync(snapshot, cancellationToken);
        var restored = await snapshots.ReadAsync(snapshot.Id, cancellationToken);
        if (IntakeFingerprint.Of(restored) != IntakeFingerprint.Of(snapshot))
        {
            throw new InvalidDataException("Persisted product snapshot differs from its canonical input.");
        }
        return new(await ProjectAsync(restored, cancellationToken), []);
    }

    internal async Task<ProjectionData> RestateAsync(string originalId, IReadOnlyList<IngestionBatch> history,
        CancellationToken token)
    {
        var original = await snapshots.ReadAsync(originalId, token);
        if (original.Versions.Restatement is not null || history.Count <= original.BatchIds.Count ||
            !history.OrderBy(batch => batch.Drop.DropDay).Take(original.BatchIds.Count)
                .Select(batch => batch.Id).SequenceEqual(original.BatchIds))
            throw new InvalidDataException("Restatement history must extend the original immutable snapshot.");
        var pins = original.Versions with
        {
            Restatement = new(original.Id, history.Max(batch => batch.Drop.DropDay))
        };
        var snapshot = SnapshotBuilder.Build(original.ReportDay, original.Cutoff, pins, history);
        await snapshots.SaveAsync(snapshot, token);
        var restored = await snapshots.ReadAsync(snapshot.Id, token);
        if (IntakeFingerprint.Of(snapshot) != IntakeFingerprint.Of(restored))
            throw new InvalidDataException("Restated snapshot differs from its pinned reconstruction.");
        return await ProjectAsync(restored, token);
    }

    /// <summary>Reopens a stored snapshot and rebuilds its projection from pinned archive inputs.</summary>
    public async Task<ProjectionData> ReloadAsync(string snapshotId, CancellationToken cancellationToken = default) =>
        await ProjectAsync(await snapshots.ReadAsync(snapshotId, cancellationToken), cancellationToken);

    public async Task<IReadOnlyList<KpiRun>> CalculateAsync(ProjectionData projection,
        CancellationToken cancellationToken = default)
    {
        var versions = projection.Snapshot.Versions.KpiVersions
            ?? throw new InvalidDataException("Snapshot has no pinned KPI versions.");
        var results = new List<KpiRun>(versions.Count);
        foreach (var version in versions.OrderBy(v => v.KpiId, StringComparer.Ordinal))
        {
            results.Add(await calculator.CalculateAsync(projection, version.DefinitionId, cancellationToken));
        }

        return results;
    }

    public async Task RecheckReportQueriesAsync(ProjectionData projection, IEnumerable<KpiRun> runs,
        CancellationToken cancellationToken)
    {
        foreach (var run in runs.DistinctBy(run => run.QueryId).OrderBy(run => run.QueryId, StringComparer.Ordinal))
        {
            await calculator.RecheckForReportAsync(projection, run, cancellationToken);
        }
    }

    private async Task<ProjectionData> ProjectAsync(DailySnapshot snapshot, CancellationToken cancellationToken)
    {
        if (snapshot.Versions.Sources is not null)
        {
            return await ProjectionData.CreateAsync(snapshot, archive, cancellationToken);
        }

        var calendar = await archive.ResolveAsync(snapshot.Versions.Calendar, cancellationToken);
        var targets = await archive.ResolveAsync(snapshot.Versions.MonthlyTargets ?? snapshot.Versions.Configuration,
            cancellationToken);
        return await ProjectionData.CreateAsync(snapshot, archive, calendar, targets, cancellationToken);
    }
}
