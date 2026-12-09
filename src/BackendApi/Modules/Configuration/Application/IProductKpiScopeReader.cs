using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal interface IProductKpiScopeReader
{
    Task<IReadOnlyDictionary<string, string[]>> ReadAsync(string[] kpiIds, CancellationToken cancellationToken,
        IReadOnlyList<KpiVersionReference>? pins = null);
}
