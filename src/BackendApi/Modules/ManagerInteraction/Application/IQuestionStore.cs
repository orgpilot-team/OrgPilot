using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.ChartPresentation.Contracts;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record StoredQuestionCandidate(string PayloadJson, string? ModelResponseContent);

internal sealed record AcceptedQuestion(string ResultRef, string ValidationReceiptRef);

internal sealed record StoredQuestionStatus(TrustedAgentJobContext Context, string State,
    string? ResultRef, string? ValidationReceiptRef, string? FailureCode, string? PayloadJson, string TraceId,
    string? ChartBundleJson = null);

// The persistence adapter enforces the durable attempt fence and atomic acceptance.
// This contract does not grant a model or caller the authority to accept a candidate.
internal interface IQuestionStore
{
    Task<StoredQuestionCandidate?> ReadCandidateAsync(AgentJobFence fence, string candidateRef,
        CancellationToken cancellationToken);
    Task<AcceptedQuestion?> ReadAcceptedAsync(AgentJobFence fence, string candidateRef,
        CancellationToken cancellationToken);
    Task<AcceptedQuestion?> AcceptAsync(AgentJobFence fence, string candidateRef, Guid? queryId,
        string answerJson, CancellationToken cancellationToken, ChartBundle? chartBundle = null);
    Task<IReadOnlyList<StoredQuestionHistory>> ReadHistoryAsync(string actorId, string organizationVersion,
        string policyVersion, DateTimeOffset? beforeCreatedAt, string? beforeJobId, int limit, CancellationToken token) =>
        Task.FromResult<IReadOnlyList<StoredQuestionHistory>>([]);
    Task<StoredQuestionStatus?> ReadStatusAsync(string jobId, string actorId, string organizationVersion,
        string policyVersion, CancellationToken cancellationToken);
}
