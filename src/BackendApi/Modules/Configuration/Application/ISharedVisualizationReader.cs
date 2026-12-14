namespace OrgPilot.BackendApi.Modules.Configuration;

internal sealed record SharedVisualizationSetting(string KpiId, string DefinitionId, string ChartType,
    string? Version, string? BaseVersion);

internal interface ISharedVisualizationReader
{
    Task<(string Id, SharedVisualizationChange Change)?> LatestAsync(string kpiId, int day, CancellationToken token);
    Task<SharedVisualizationSetting> ReadAsync(string kpiId, string definitionId, string policyVersion, int day, bool useCurrent,
        CancellationToken token);
}
