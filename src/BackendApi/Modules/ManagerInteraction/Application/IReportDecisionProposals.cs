using OrgPilot.BackendApi.Modules.Configuration;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record ReportDecisionProposal(string SourceRef, string ReportId, string ValidationReceiptRef,
    string Action, string[] RequiredScopes, DateOnly Deadline, DecisionSuccessCriterion Criterion,
    string? ReportVersionRef = null)
{
    internal static string BuildSourceRef(string blockId, string optionId) => blockId + "/" + optionId;

    internal Guid DecisionId => AdoptionId(SourceRef, ValidationReceiptRef);

    internal static Guid AdoptionId(string sourceRef, string validationReceiptRef) =>
        new(Convert.FromHexString(ConfigurationFingerprint.Of(new
        {
            SourceRef = sourceRef,
            ValidationReceiptRef = validationReceiptRef
        })[..32]));
}

internal interface IReportDecisionProposals
{
    Task<IReadOnlyList<ReportDecisionProposal>> ReadAsync(DecisionActor actor, CancellationToken cancellationToken,
        bool includePublication = false);
    Task<DecisionSourceDetails> ReadDecisionSourceAsync(DecisionActor actor, Guid decisionId, string receipt,
        CancellationToken token) => Task.FromResult(DecisionSourceDetails.Empty("unavailable"));
}
