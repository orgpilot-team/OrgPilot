using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Persistence;

namespace OrgPilot.BackgroundWorker.Modules.Kpi;

public sealed record ParityReceipt(string Id, string DefinitionId, string SnapshotId,
    string ProjectionHash, string ReferenceSqlHash, string PostgreSqlHash,
    int ReferenceCount, int ProductCount, bool Passed, IReadOnlyList<string> Differences,
    string ReferenceResultHash, string ProductResultHash, string TraceId);

// This adapter owns the relational mapping and append-only writes.
public sealed class KpiRegistry(SnapshotKpiDbContext db) : IKpiRegistry
{
    public async Task RegisterAsync(KpiDefinition definition, CancellationToken cancellationToken = default)
    {
        if (definition.Id != IntakeFingerprint.Of(definition with
        {
            Id = ""
        }) ||
            !BaselineKpiSql.IsKnown(definition))
        {
            throw new InvalidDataException("Unregistered or modified definition.");
        }

        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO kpi.definitions ("Id", "KpiId", "EntityId", "Name", "Unit", "Direction", "Rule", "Target",
                "Warn", "Crit", "EscalateAfterDays", "Dimension", "Owner", "Precision", "ReferenceSql",
                "PostgreSql", "Dependencies", "Window", "DictionaryHash")
            VALUES ({definition.Id}, {definition.KpiId}, {definition.EntityId}, {definition.Name}, {definition.Unit},
                {definition.Direction}, {definition.Rule}, {definition.Target}, {definition.Warn}, {definition.Crit},
                {definition.EscalateAfterDays}, {definition.Dimension}, {definition.Owner}, {definition.Precision},
                {definition.ReferenceSql}, {definition.PostgreSql}, {definition.Dependencies.ToArray()},
                {(int)definition.Window}, {definition.DictionaryHash})
            ON CONFLICT ("Id") DO NOTHING
            """, cancellationToken);
    }

    public async Task<KpiDefinition> ReadAsync(string definitionId, CancellationToken cancellationToken = default)
    {
        var row = await db.Definitions.AsNoTracking().SingleAsync(x => x.Id == definitionId, cancellationToken);
        return Restore(row);
    }

    public async Task<IReadOnlyList<KpiDefinition>> ReadManyAsync(string[] definitionIds,
        CancellationToken cancellationToken = default)
    {
        var rows = await db.Definitions.AsNoTracking().Where(row => definitionIds.Contains(row.Id))
            .ToArrayAsync(cancellationToken);
        if (rows.Length != definitionIds.Length)
        {
            throw new InvalidDataException("One or more pinned KPI definitions could not be loaded.");
        }

        return rows.OrderBy(row => row.KpiId, StringComparer.Ordinal).Select(Restore).ToArray();
    }

    private static KpiDefinition Restore(StoredDefinition row)
    {
        var definition = new KpiDefinition(row.Id,
            row.KpiId, row.EntityId, row.Name, row.Unit, row.Direction, row.Rule, row.Target, row.Warn, row.Crit,
            row.EscalateAfterDays, row.Dimension, row.Owner, row.Precision, row.ReferenceSql, row.PostgreSql,
            Array.AsReadOnly(row.Dependencies), row.Window, row.DictionaryHash);
        if (IntakeFingerprint.Of(definition with
        {
            Id = ""
        }) != row.Id)
        {
            throw new InvalidDataException("Registered KPI identity mismatch.");
        }

        return definition;
    }

    public async Task<IReadOnlyList<KpiRun>> ReadRunsAsync(string snapshotId, CancellationToken cancellationToken)
    {
        var runs = await db.KpiRuns.AsNoTracking().Where(run => run.SnapshotId == snapshotId)
            .ToArrayAsync(cancellationToken);
        var ids = runs.Select(run => run.Id).ToArray();
        var rows = await db.KpiPoints.AsNoTracking().Where(point => ids.Contains(point.QueryId))
            .OrderBy(point => point.Ordinal).ToArrayAsync(cancellationToken);
        var points = rows.ToLookup(row => row.QueryId, StringComparer.Ordinal);
        return runs.OrderBy(run => run.KpiId, StringComparer.Ordinal).Select(run => new KpiRun(
            run.Id, run.SnapshotId, run.DefinitionId, run.KpiId, run.Unit, run.Precision, run.ProjectionHash, run.Sql,
            points[run.Id].Select(p => new KpiPoint(p.Date, p.Dimension, p.Value, p.Status)).ToArray(), run.ResultHash))
            .ToArray();
    }

    public async Task<bool> HasReportQueryCheckAsync(KpiRun run, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<bool>($"""
            SELECT kpi.has_report_query_check({run.QueryId}, {run.ResultHash},
                CAST({JsonSerializer.Serialize(run.Points)} AS jsonb)) AS "Value"
            """).SingleAsync(cancellationToken);

    public async Task<bool> RecordReportQueryCheckAsync(KpiRun run, CancellationToken cancellationToken) =>
        await db.Database.SqlQuery<bool>($"""
            SELECT kpi.record_report_query_check({run.QueryId}, {run.ResultHash},
                CAST({JsonSerializer.Serialize(run.Points)} AS jsonb),
                {Activity.Current?.TraceId.ToString() ?? ""}) AS "Value"
            """).SingleAsync(cancellationToken);

    public async Task SaveRunAsync(KpiRun run, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO kpi.query_runs ("Id", "SnapshotId", "DefinitionId", "KpiId", "Unit", "Precision",
                "ProjectionHash", "Sql", "ResultHash", "TraceId")
            VALUES ({run.QueryId}, {run.SnapshotId}, {run.DefinitionId}, {run.KpiId}, {run.Unit}, {run.Precision},
                {run.ProjectionHash}, {run.Sql}, {run.ResultHash}, {Activity.Current?.TraceId.ToString() ?? ""})
            ON CONFLICT ("Id") DO NOTHING
            """, cancellationToken);
        if (inserted == 1)
        {
            var points = JsonSerializer.Serialize(run.Points);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO kpi.query_points ("QueryId", "Ordinal", "Date", "Dimension", "Value", "Status")
                SELECT {run.QueryId}, (p.ordinality - 1)::integer, (p.point->>'Date')::date,
                    p.point->>'Dimension', (p.point->>'Value')::numeric, p.point->>'Status'
                FROM jsonb_array_elements(CAST({points} AS jsonb)) WITH ORDINALITY p(point, ordinality)
                """, cancellationToken);
        }
        else
        {
            var previous = await db.KpiRuns.AsNoTracking().SingleAsync(x => x.Id == run.QueryId, cancellationToken);
            if (previous.ResultHash != run.ResultHash || previous.SnapshotId != run.SnapshotId ||
                previous.DefinitionId != run.DefinitionId || previous.ProjectionHash != run.ProjectionHash)
            {
                throw new InvalidDataException("Repeated query produced a different immutable result.");
            }
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
