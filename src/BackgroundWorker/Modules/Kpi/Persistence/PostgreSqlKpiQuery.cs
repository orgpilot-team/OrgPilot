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

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var settings = new NpgsqlCommand("SET TRANSACTION READ ONLY; SET LOCAL TIME ZONE 'Asia/Tehran'; SET LOCAL statement_timeout = '60s'", connection, transaction))
        {
            await settings.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = new NpgsqlCommand(PostgreSqlProjection.Bind(definition.PostgreSql), connection, transaction);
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
