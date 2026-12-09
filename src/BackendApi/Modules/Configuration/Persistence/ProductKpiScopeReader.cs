using Npgsql;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

// Read only the KPI-owned eligibility views. Do not read SQL or unregistered definitions.
internal sealed class ProductKpiScopeReader(NpgsqlDataSource source) : IProductKpiScopeReader
{
    public async Task<IReadOnlyDictionary<string, string[]>> ReadAsync(string[] kpiIds,
        CancellationToken cancellationToken, IReadOnlyList<KpiVersionReference>? pins = null)
    {
        await using var command = source.CreateCommand("""
            SELECT DISTINCT b."KpiId", b."EntityId", b."Id"
            FROM kpi.product_threshold_bases b WHERE b."KpiId" = ANY(@ids)
            """);
        command.Parameters.AddWithValue("ids", kpiIds);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<(string Kpi, string Scope)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var kpi = reader.GetString(0);
            var pin = pins?.SingleOrDefault(v => v.KpiId == kpi);
            if (pin is not null && (pin.Disabled || pin.DefinitionId != reader.GetString(2)))
            {
                continue;
            }
            rows.Add((kpi, reader.GetString(1)));
        }

        return rows.GroupBy(row => row.Kpi, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(row => row.Scope).Distinct(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);
    }
}
