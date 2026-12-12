using OrgPilot.BackendApi.Modules.Configuration;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record ReportDecisionProposal(string SourceRef, string ReportId, string ValidationReceiptRef,
    string Action, string[] RequiredScopes, DateOnly Deadline, DecisionSuccessCriterion Criterion,
    string? ReportVersionRef = null)
{
    internal static string BuildSourceRef(string blockId, string optionId) => blockId + "/" + optionId;

    internal Guid DecisionId =>
        new(Convert.FromHexString(ConfigurationFingerprint.Of(new { SourceRef, ValidationReceiptRef })[..32]));
}

internal interface IReportDecisionProposals
{
    Task<IReadOnlyList<ReportDecisionProposal>> ReadAsync(DecisionActor actor, CancellationToken cancellationToken,
        bool includePublication = false);
}
