using Npgsql;

namespace OrgPilot.BackendApi.Modules.Configuration;

// Read only the KPI-owned eligibility views. Do not read SQL or unregistered definitions.
internal sealed class ProductKpiScopeReader(NpgsqlDataSource source)
{
    internal async Task<IReadOnlyDictionary<string, string[]>> ReadAsync(string[] kpiIds,
        CancellationToken cancellationToken)
    {
        await using var command = source.CreateCommand("""
            SELECT DISTINCT v."KpiId", s."EntityId"
            FROM kpi.eligible_versions v JOIN kpi.eligible_version_scopes s USING ("DefinitionId")
            WHERE v."KpiId" = ANY(@ids)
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
