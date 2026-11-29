using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OrgPilot.BackgroundWorker.Persistence;

namespace OrgPilot.BackgroundWorker.Modules.Intake;

public sealed class IngestionBatchStore(SnapshotKpiDbContext db) : IIngestionBatchStore
{
    public async Task SaveAsync(IngestionBatch batch, CancellationToken cancellationToken = default)
    {
        var metadata = JsonSerializer.Serialize(new BatchMetadata(batch.Drop, batch.Issues));
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO intake.batches ("Id", "DropDay", "Payload", "TraceId")
            VALUES ({batch.Id}, {batch.Drop.DropDay}, CAST({metadata} AS jsonb), {Activity.Current?.TraceId.ToString() ?? ""})
            ON CONFLICT ("Id") DO NOTHING
            """, cancellationToken);
        if (inserted == 1)
        {
            foreach (var group in batch.Facts.GroupBy(fact => fact.Source))
            {
                var table = CanonicalTables.Sources.Single(source => source.Name == group.Key);
                var rows = JsonSerializer.Serialize(group);
                await db.Database.ExecuteSqlRawAsync(InsertSql(table),
                    [new NpgsqlParameter("batchId", batch.Id), new NpgsqlParameter("facts", rows)], cancellationToken);
            }
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IngestionBatch> ReadAsync(string id, CancellationToken cancellationToken = default) =>
        (await ReadManyAsync([id], cancellationToken)).Single();

    public async Task<IReadOnlyList<IngestionBatch>> ReadManyAsync(string[] ids, CancellationToken cancellationToken = default)
    {
        var batches = await db.Batches.AsNoTracking().Where(row => ids.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, cancellationToken);
        var rows = await db.Database.SqlQueryRaw<FactRow>(ReadFactsSql, new NpgsqlParameter("batchIds", ids))
            .ToListAsync(cancellationToken);
        var facts = rows.ToLookup(row => row.BatchId, StringComparer.Ordinal);
        return ids.Select(id =>
        {
            if (!batches.TryGetValue(id, out var batch))
            {
                throw new InvalidDataException("Referenced intake batch is missing.");
            }

            var metadata = JsonSerializer.Deserialize<BatchMetadata>(batch.Payload)
                ?? throw new InvalidDataException("Invalid persisted intake batch.");
            if (metadata.Drop.DropDay != batch.DropDay)
            {
                throw new InvalidDataException("Intake batch day differs from its metadata.");
            }

            var bySource = facts[id].ToLookup(row => row.Source, StringComparer.Ordinal);
            var ordered = metadata.Drop.Sources.SelectMany(source => bySource[source.Source]
                .OrderBy(row => row.RecordNumber)).Select(row => row.ToFact(batch.DropDay)).ToArray();
            return new IngestionBatch(id, metadata.Drop, Array.AsReadOnly(ordered), metadata.Issues);
        }).ToArray();
    }

    // Table and column identifiers are from the compiled canonical source registry.
    private static string InsertSql(SourceTable table)
    {
        var columns = string.Join(", ", table.Columns.Select(column => Quote(column.Name)));
        var types = string.Join(", ", table.Columns.Select(column => $"{Quote(column.Name)} {column.PostgreSqlType}"));
        return $"""
            INSERT INTO intake.{Quote(table.Name)} ("BatchId", "RecordNumber", "Key", "EffectiveDate",
                "SchemaVersion", "ArchiveSha256", "ArchiveSize", {columns})
            SELECT @batchId, f."RecordNumber", f."Key", f."EffectiveDate", f."SchemaVersion",
                f."Archive"->>'Sha256', (f."Archive"->>'Size')::bigint, v.*
            FROM jsonb_to_recordset(CAST(@facts AS jsonb)) AS f("RecordNumber" integer, "Key" text,
                "EffectiveDate" date, "SchemaVersion" text, "Archive" jsonb, "ValuesJson" text)
            CROSS JOIN LATERAL jsonb_to_record(CAST(f."ValuesJson" AS jsonb)) AS v({types})
            """;
    }

    private static readonly string ReadFactsSql = string.Join("\nUNION ALL\n", CanonicalTables.Sources.Select(table =>
    {
        var fields = string.Join(", ", table.Columns.Select(column =>
            $"'{column.Name}', " + (column.PostgreSqlType == "timestamp without time zone"
                ? $"to_char({Quote(column.Name)}, 'YYYY-MM-DD HH24:MI:SS')" : Quote(column.Name))));
        return $"""
            SELECT '{table.Name}' AS "Source", "BatchId", "RecordNumber", "Key", "EffectiveDate",
                "SchemaVersion", "ArchiveSha256", "ArchiveSize", jsonb_build_object({fields})::text AS "Values"
            FROM intake.{Quote(table.Name)} WHERE "BatchId" = ANY(@batchIds)
            """;
    }));

    private static string Quote(string name) => "\"" + name + "\"";

    private sealed record BatchMetadata(DropRead Drop, IReadOnlyList<IntakeIssue> Issues);

    private sealed record FactRow(string Source, string BatchId, int RecordNumber, string Key, DateOnly EffectiveDate,
        string SchemaVersion, string ArchiveSha256, long ArchiveSize, string Values)
    {
        public CanonicalFact ToFact(int dropDay)
        {
            var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(Values)
                ?? throw new InvalidDataException("Invalid persisted canonical row.");
            var ordered = new SortedDictionary<string, JsonElement>(values, StringComparer.Ordinal);
            return new(Source, Key, EffectiveDate, dropDay, SchemaVersion, new(ArchiveSha256, ArchiveSize),
                RecordNumber, JsonSerializer.Serialize(ordered));
        }
    }
}
