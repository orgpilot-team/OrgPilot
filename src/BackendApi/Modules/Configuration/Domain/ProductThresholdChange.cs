using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

// DefinitionVersion keeps the existing configuration.approved_versions contract compatible.
internal sealed record ProductThresholdChange(string KpiId, string DefinitionVersion,
    string CurrentDefinitionId, OperationalThresholdProof ThresholdProof, decimal? Target, decimal? Warn,
    string OrganizationVersion, string BaseCandidateId, string PolicyVersion)
{
    internal const string CommandPrefix = "product:threshold:";
}
