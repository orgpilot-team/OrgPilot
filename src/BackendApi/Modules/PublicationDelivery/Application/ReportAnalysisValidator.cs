using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record AnalysisValidationResult(string Status, IReadOnlyList<ReportRuleIssue> Issues,
    string? ReviewInput = null, BoundReview? Review = null);

// Backend is the only gate owner. Runtime may request a review projection
// and submit its evidence of a model call; it cannot choose the verdict.
internal sealed class ReportAnalysisValidator(IAgentJobRepository jobs, ReportAnalysisContextService contexts,
    ReportEvidenceService evidence, PostgreSqlReportGenerationStore generations, PostgreSqlReportReviewStore reviews)
{
    internal async Task<AnalysisValidationResult> PrepareReviewAsync(AgentJobFence fence, string reportId,
        string candidateRef, Guid generationCall, string generationRequest, CancellationToken cancellationToken)
    {
        var job = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (job?.JobType != "AnalyzeSignal" || job.Context.SnapshotId is not { } snapshotId ||
            await contexts.PrepareAsync(fence, reportId, cancellationToken) is not { } input ||
            await generations.ReadAsync(fence, candidateRef, generationCall, cancellationToken) is not { } generation ||
            generation.InputContextRef != job.InputContextRef ||
            ReportGenerationBinding.Verify(generation, input.InputJson, input.ContextHash, generationRequest)
                is not { } bound)
        {
            return InvalidContext();
        }

        var issues = bound.Issues;
        if (issues.Count == 0)
        {
            var snapshot = new EvidenceSnapshot(snapshotId, job.Context.OrganizationVersion, job.Context.PolicyVersion);
            var owners = await evidence.ReadDecisionOwnerScopesAsync(new(job.Context.ActorId), snapshot, cancellationToken);
            if (owners is null)
            {
                return InvalidContext();
            }

            issues = ReportDecisionProposalRules.Check(input.InputJson, generation.CandidatePayload, owners);
        }

        if (issues.Count != 0)
        {
            return new(issues.Any(issue => issue.HardRejection) ? "rejected" : "needs-correction", issues);
        }

        var reviewInput = ReportSemanticReviewBuilder.ForAnalysis(candidateRef, input.InputJson, generation.CandidatePayload);
        if (await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return InvalidContext();
        }

        // No-claim candidates need an explicit not-required receipt before
        // acceptance. This result is not itself an acceptance.
        return reviewInput is null ? new("review-not-required", []) : new("review-required", [], reviewInput);
    }

    internal async Task<AnalysisValidationResult> VerifyReviewAsync(AgentJobFence fence, string reportId,
        string candidateRef, Guid generationCall, string generationRequest, string reviewRef, Guid reviewCall,
        string reviewRequest, CancellationToken cancellationToken)
    {
        var precheck = await PrepareReviewAsync(fence, reportId, candidateRef, generationCall, generationRequest,
            cancellationToken);
        if (precheck.Status != "review-required")
        {
            return precheck;
        }

        // Recreate the authorized input at the point of validation. Review
        // cannot override a failed or revoked deterministic authorization.
        if (await contexts.PrepareAsync(fence, reportId, cancellationToken) is not { } input ||
            await reviews.ReadAsync(fence, candidateRef, reviewRef, reviewCall, cancellationToken) is not { } stored ||
            ReportReviewBinding.Verify(stored, input.InputJson, reviewRequest) is not { } review ||
            await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return InvalidContext();
        }

        return new(review.Verdict switch
        {
            "pass" => "review-passed",
            "needs_correction" => "needs-correction",
            _ => "rejected"
        }, [], Review: review);
    }

    private static AnalysisValidationResult InvalidContext() =>
        new("rejected", [new("DV-04", "/", "unverified-generation-or-review-context", true)]);
}
