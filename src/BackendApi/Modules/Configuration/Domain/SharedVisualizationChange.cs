using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

// Native additional KPI results are scalar daily series. Line shows a trend;
// bar explicitly compares ordered daily categories, not additive components.
internal sealed record SharedVisualizationChange(string KpiId, string DefinitionId, OperationalThresholdProof Proof,
    string ChartType, string? BaseVersion, string OrganizationVersion, string PolicyVersion)
{
    internal const string Prefix = "product:visualization:";
    internal static bool IsSupported(string? chartType) => chartType is "line" or "bar";
}
