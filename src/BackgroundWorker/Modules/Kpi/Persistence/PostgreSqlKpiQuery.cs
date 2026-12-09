using System.Globalization;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;

namespace OrgPilot.BackgroundWorker.Persistence;

public sealed class PostgreSqlKpiQuery(string connectionString) : IKpiReadQuery
{
    // Used by acceptance against a candidate; product execution is gated by KpiCalculator.
    public async Task<IReadOnlyList<KpiPoint>> ExecuteCandidateAsync(ProjectionData data,
        KpiDefinition definition, CancellationToken cancellationToken = default)
    {
        if (!BaselineKpiSql.IsKnown(definition))
        {
            throw new InvalidDataException("Only registered baseline SQL may execute.");
        }

        return await ExecuteAsync(data, definition, definition.PostgreSql, cancellationToken);
    }

    // No raw facts leave the Worker. A raw daily amount is usable only when
    // it reproduces the available immutable daily KPI at its published precision.
    public async Task<IReadOnlyList<KpiPoint>> ReadExactRevenueAsync(ProjectionData data,
        KpiDefinition definition, KpiRun run, CancellationToken cancellationToken = default)
    {
        if (PeriodRevenueSql.Resolve(definition) is not { } sql ||
            run.DefinitionId != definition.Id || run.KpiId != definition.KpiId ||
            run.SnapshotId != data.Snapshot.Id || run.ProjectionHash != data.Hash ||
            run.Sql != definition.PostgreSql || run.Unit != definition.Unit ||
            run.Precision != definition.Precision ||
            run.ResultHash != OrgPilot.BackgroundWorker.Modules.Intake.IntakeFingerprint.Of(run.Points))
            return [];

        var raw = await ExecuteAsync(data, definition, sql, cancellationToken);
        var available = run.Points.Where(point => point.Status == "available" && point.Value.HasValue &&
            point.Dimension is null).ToDictionary(point => point.Date);
        var exact = raw.Where(point => point.Value.HasValue && point.Dimension is null &&
            available.TryGetValue(point.Date, out var verified) &&
            PeriodRevenueSql.ToMillions(point.Value.Value) == verified.Value).ToArray();
        return exact.Length == available.Count && exact.Select(point => point.Date).Distinct().Count() == exact.Length
            ? exact : [];
    }

    private async Task<IReadOnlyList<KpiPoint>> ExecuteAsync(ProjectionData data, KpiDefinition definition,
        string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var settings = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL TIME ZONE 'Asia/Tehran'; SET LOCAL statement_timeout = '60s'", connection, transaction))
        {
            await settings.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = new NpgsqlCommand(PostgreSqlProjection.Bind(sql), connection, transaction);
        command.Parameters.AddWithValue("data", data.InputFor(definition.Dependencies));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var date = reader.GetOrdinal("d");
        var value = reader.GetOrdinal("value");
        var dimension = definition.Dimension is null ? -1 : reader.GetOrdinal("dim");
        var rows = new List<KpiPoint>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var day = reader.GetFieldValue<DateOnly>(date);
            if (day > data.Snapshot.Cutoff)
            {
                continue;
            }

            rows.Add(new(day, dimension < 0 || reader.IsDBNull(dimension) ? null : reader.GetString(dimension),
                reader.IsDBNull(value) ? null : Convert.ToDecimal(reader.GetValue(value), CultureInfo.InvariantCulture)));
        }
        return rows.OrderBy(x => x.Date).ThenBy(x => x.Dimension, StringComparer.Ordinal).ToArray();
    }
}
