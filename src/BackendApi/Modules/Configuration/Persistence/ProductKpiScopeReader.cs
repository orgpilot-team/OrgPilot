using Npgsql;

namespace OrgPilot.BackendApi.Modules.Configuration;

// Read only the KPI-owned eligibility views. Do not read SQL or unregistered definitions.
internal sealed class ProductKpiScopeReader(NpgsqlDataSource source)
{
    internal async Task<IReadOnlyDictionary<string, string[]>> ReadAsync(string[] kpiIds,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT DISTINCT b."KpiId", b."EntityId"
            FROM kpi.product_threshold_bases b WHERE b."KpiId" = ANY(@ids)
            """);
        command.Parameters.AddWithValue("ids", kpiIds);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<(string Kpi, string Scope)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        return rows.GroupBy(row => row.Kpi, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(row => row.Scope).ToArray(),
                StringComparer.Ordinal);
    }
}
