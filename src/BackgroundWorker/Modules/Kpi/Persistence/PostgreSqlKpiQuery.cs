using System.Globalization;
using OrgPilot.Foundation.Configuration;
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
        if (definition.DictionaryHash == NativeKpiSql.Policy)
        {
            if (definition.ReferenceSql != "" ||
                definition.Window != KpiWindow.Day || definition.Dimension is not null ||
                !definition.KpiId.StartsWith("P_", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Only validated registered SQL may execute.");
            }
            var plan = NativeKpiSql.Parse(definition.PostgreSql, definition.EntityId);
            if (plan.Sql != definition.PostgreSql ||
                !definition.Dependencies.SequenceEqual([plan.Source], StringComparer.Ordinal))
            {
                throw new InvalidDataException("Native SQL and dependencies differ from the registered grammar.");
            }
        }
        else if (!BaselineKpiSql.IsKnown(definition))
        {
            throw new InvalidDataException("Only validated registered SQL may execute.");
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
        {
            return [];
        }

        var raw = await ExecuteAsync(data, definition, sql, cancellationToken);
        var available = run.Points.Where(point => point.Status == "available" && point.Value.HasValue &&
            point.Dimension is null).ToDictionary(point => point.Date);
        var exact = raw.Where(point => point.Value.HasValue && point.Dimension is null &&
            available.TryGetValue(point.Date, out var verified) &&
            PeriodRevenueSql.ToMillions(point.Value.Value) == verified.Value).ToArray();
        return exact.Length == available.Count && exact.Select(point => point.Date).Distinct().Count() == exact.Length
            ? exact : [];
    }

    public async Task<IReadOnlyList<KpiPeriodValue>> ReadPopulationPeriodsAsync(ProjectionData data,
        KpiDefinition definition, KpiRun run, CancellationToken token = default)
    {
        if (run.DefinitionId != definition.Id || run.KpiId != definition.KpiId ||
            run.SnapshotId != data.Snapshot.Id || run.ProjectionHash != data.Hash ||
            run.Sql != definition.PostgreSql || run.Unit != definition.Unit || run.Precision != definition.Precision ||
            run.ResultHash != OrgPilot.BackgroundWorker.Modules.Intake.IntakeFingerprint.Of(run.Points))
        {
            return [];
        }

        if (PeriodPopulationSql.SupportsMonthToDate(definition))
        {
            return PeriodPopulationSql.MonthToDateValues(definition, data.MonthStarts, run.Points)
                .Where(period => period.Through <= data.Snapshot.Cutoff).ToArray();
        }
        if (PeriodPopulationSql.Resolve(definition) is not { } sql)
        {
            return [];
        }
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using (var settings = new NpgsqlCommand(
            "SET TRANSACTION READ ONLY; SET LOCAL TIME ZONE 'Asia/Tehran'; SET LOCAL statement_timeout = '60s'",
            connection, transaction))
            await settings.ExecuteNonQueryAsync(token);
        // Keep the existing 60-second server-side statement limit authoritative.
        // Allow five seconds for PostgreSQL's timeout response and network reads;
        // Npgsql's default 30-second limit otherwise aborts valid long-period queries.
        await using var command = new NpgsqlCommand(PostgreSqlProjection.Bind(sql), connection, transaction)
        {
            CommandTimeout = 65
        };
        command.Parameters.AddWithValue("data", data.InputFor(definition.Dependencies));
        var rows = new List<KpiPeriodValue>();
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            while (await reader.ReadAsync(token))
            {
                if (reader.IsDBNull(3))
                {
                    continue;
                }
                rows.Add(new(reader.GetFieldValue<DateOnly>(0), reader.GetFieldValue<DateOnly>(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetDecimal(3)));
            }
        }
        var daily = run.Points.Where(point => point.Status == "available" && point.Value.HasValue)
            .ToDictionary(point => (point.Date, point.Dimension));
        var reproduced = rows.Where(row => row.From == row.Through &&
            daily.TryGetValue((row.From, row.Dimension), out var point) && point.Value == row.Value)
            .Select(row => (row.From, row.Dimension)).ToHashSet();
        if (reproduced.Count != daily.Count)
        {
            return [];
        }
        return rows.Where(row => row.Through > row.From && row.Through <= data.Snapshot.Cutoff &&
            row.Through.DayNumber - row.From.DayNumber < 30 &&
            Enumerable.Range(0, row.Through.DayNumber - row.From.DayNumber + 1)
                .All(offset => reproduced.Contains((row.From.AddDays(offset), row.Dimension))))
            .OrderBy(row => row.From).ThenBy(row => row.Through).ThenBy(row => row.Dimension, StringComparer.Ordinal)
            .ToArray();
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
