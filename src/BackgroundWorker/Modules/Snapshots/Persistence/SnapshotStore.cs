using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Persistence;

namespace OrgPilot.BackgroundWorker.Modules.Snapshots;

public sealed record SnapshotReference(string Id, int ReportDay, DateOnly Cutoff,
    PinnedVersions Versions, IReadOnlyList<string> BatchIds);

public sealed class SnapshotStore(SnapshotKpiDbContext db, IIngestionBatchStore batches) : ISnapshotStore
{
    public async Task SaveAsync(DailySnapshot snapshot, CancellationToken cancellationToken = default)
    {
        // Persist immutable batch references, not another complete copy of every historical row.
        var payload = JsonSerializer.Serialize(new SnapshotMetadata(snapshot.Cutoff, snapshot.Versions));
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO snapshots.snapshots ("Id", "ReportDay", "Payload", "TraceId")
            VALUES ({snapshot.Id}, {snapshot.ReportDay}, CAST({payload} AS jsonb), {Activity.Current?.TraceId.ToString() ?? ""})
            ON CONFLICT ("Id") DO NOTHING
            """, cancellationToken);
        if (inserted == 1)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO snapshots.batch_refs ("SnapshotId", "Ordinal", "BatchId")
                SELECT {snapshot.Id}, (r.ordinality - 1)::integer, r.batch
                FROM unnest({snapshot.BatchIds.ToArray()}) WITH ORDINALITY r(batch, ordinality)
                """, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<SnapshotReference> ReadReferenceAsync(string id, CancellationToken cancellationToken = default)
    {
        var row = await db.Snapshots.AsNoTracking().SingleAsync(x => x.Id == id, cancellationToken);
        var metadata = JsonSerializer.Deserialize<SnapshotMetadata>(row.Payload)
            ?? throw new InvalidDataException("Invalid snapshot reference.");
        var ids = await db.SnapshotBatches.AsNoTracking().Where(link => link.SnapshotId == id)
            .OrderBy(link => link.Ordinal).Select(link => link.BatchId).ToArrayAsync(cancellationToken);
        return new(id, row.ReportDay, metadata.Cutoff, metadata.Versions, ids);
    }

    public async Task<DailySnapshot> ReadAsync(string id, CancellationToken cancellationToken = default)
    {
        var reference = await ReadReferenceAsync(id, cancellationToken);
        var source = await batches.ReadManyAsync(reference.BatchIds.ToArray(), cancellationToken);
        var result = SnapshotBuilder.Build(reference.ReportDay, reference.Cutoff, reference.Versions, source);
        if (result.Id != id)
        {
            throw new InvalidDataException("Snapshot identity mismatch.");
        }

        return result;
    }

    private sealed record SnapshotMetadata(DateOnly Cutoff, PinnedVersions Versions);
}
