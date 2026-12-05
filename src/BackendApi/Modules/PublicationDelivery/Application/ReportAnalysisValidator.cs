using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record AnalysisValidationResult(string Status, IReadOnlyList<ReportRuleIssue> Issues,
    string? ReviewInput = null, BoundReview? Review = null);

// Backend is the only gate owner. Runtime may request a review projection
// and submit its evidence of a model call; it cannot choose the verdict.
internal sealed class ReportAnalysisValidator(IAgentJobRepository jobs, ReportAnalysisContextService contexts,
    ReportEvidenceService evidence, PostgreSqlReportGenerationStore generations, PostgreSqlReportReviewStore reviews,
    PostgreSqlAnalysisAcceptanceStore acceptance, ReportSupplementaryEvidenceService supplementary)
{
    private sealed record Gate(AnalysisValidationResult Result, AuthorizedAnalysisInput? Input = null,
        StoredGenerationBinding? Generation = null);

    internal async Task<AnalysisValidationResult> PrepareReviewAsync(AgentJobFence fence, string reportId,
        string candidateRef, Guid generationCall, string generationRequest, CancellationToken cancellationToken) =>
        (await CheckGenerationAsync(fence, reportId, candidateRef, generationCall, generationRequest, cancellationToken)).Result;

    internal async Task<AnalysisValidationResult> VerifyReviewAsync(AgentJobFence fence, string reportId,
        string candidateRef, Guid generationCall, string generationRequest, string reviewRef, Guid reviewCall,
        string reviewRequest, CancellationToken cancellationToken) =>
        (await CheckReviewAsync(fence, new(reportId, candidateRef, generationCall, generationRequest,
            reviewRef, reviewCall, reviewRequest), cancellationToken)).Result;

    internal async Task<AcceptedAnalysis?> AcceptAsync(AgentJobFence fence, AnalysisAcceptanceRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.HasReview && !request.HasNoReview)
        {
            return null;
        }

        // Terminal recovery returns only the previous result identifiers for the exact
        // original attempt and request. It cannot grant access to the block itself.
        if (await acceptance.ReadAcceptedAsync(fence, request, cancellationToken) is { } existing)
        {
            return existing;
        }

        var gate = request.HasReview
            ? await CheckReviewAsync(fence, request, cancellationToken)
            : await CheckGenerationAsync(fence, request.ReportId, request.CandidateRef,
                request.GenerationCall, request.GenerationRequest, cancellationToken);
        if (gate.Input is not { } input || gate.Result.Status !=
            (request.HasReview ? "review-passed" : "review-not-required"))
        {
            // A concurrent exact request may have settled while we reauthorized.
            return await acceptance.ReadAcceptedAsync(fence, request, cancellationToken);
        }

        return await acceptance.AcceptAsync(fence, request, input, cancellationToken);
    }

    internal async Task<AnalysisCorrectionPlan?> PrepareCorrectionAsync(AgentJobFence fence,
        AnalysisAcceptanceRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasReview && !request.HasNoReview) return null;
        var gate = request.HasReview
            ? await CheckReviewAsync(fence, request, cancellationToken)
            : await CheckGenerationAsync(fence, request.ReportId, request.CandidateRef,
                request.GenerationCall, request.GenerationRequest, cancellationToken);
        if (gate.Result.Status != "needs-correction" || gate.Input is not { } input ||
            gate.Generation is not { Revision: 1, CorrectionReceipt: null } generation)
        {
            return null;
        }

        var projection = gate.Result.Review is null ? null : ReportSemanticReviewBuilder.ForAnalysis(
            request.CandidateRef, input.Input.InputJson, generation.CandidatePayload, input.ModelInputJson);
        var prompt = ReportCorrectionPrompt.ForAnalysis(gate.Result.Issues, gate.Result.Review, projection,
            input.ModelInputJson is not null);
        if (prompt is null) return null;
        return await acceptance.PrepareCorrectionAsync(fence, request, input, gate.Result, prompt, cancellationToken);
    }

    private async Task<Gate> CheckGenerationAsync(AgentJobFence fence, string reportId,
        string candidateRef, Guid generationCall, string generationRequest, CancellationToken cancellationToken)
    {
        var job = await jobs.ReadLeasedContextAsync(fence, cancellationToken);
        if (job?.JobType != "AnalyzeSignal" || job.Context.SnapshotId is not { } snapshotId ||
            await contexts.PrepareForValidationAsync(fence, reportId, cancellationToken) is not { } input ||
            await generations.ReadAsync(fence, candidateRef, generationCall, cancellationToken) is not { } generation)
        {
            return InvalidContext();
        }

        if (generation.InputContextRef != job.InputContextRef)
        {
            var final = await supplementary.PrepareSealedForValidationAsync(fence, reportId,
                generation.InputContextRef, cancellationToken);
            if (final is null)
            {
                return InvalidContext();
            }

            input = final;
        }

        if (ReportGenerationBinding.Verify(generation, input.Input.InputJson, input.Input.ContextHash, generationRequest,
                input.ModelInputJson)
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

            issues = ReportDecisionProposalRules.Check(input.Input.InputJson, generation.CandidatePayload, owners);
        }

        if (issues.Count != 0)
        {
            var result = new AnalysisValidationResult(
                issues.Any(issue => issue.HardRejection) ? "rejected" : "needs-correction", issues);
            if ((result.Status == "rejected" || generation.Revision > 1) &&
                !await acceptance.RecordRejectionAsync(fence,
                    new(reportId, candidateRef, generationCall, generationRequest, null, null, null),
                    input, result, cancellationToken))
            {
                return InvalidContext();
            }

            return new(result, input, generation);
        }

        var reviewInput = ReportSemanticReviewBuilder.ForAnalysis(candidateRef, input.Input.InputJson, generation.CandidatePayload,
            input.ModelInputJson);
        if (await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return InvalidContext();
        }

        // No-claim candidates need an explicit not-required receipt before acceptance.
        return new(reviewInput is null ? new("review-not-required", []) :
            new("review-required", [], reviewInput), input, generation);
    }

    private async Task<Gate> CheckReviewAsync(AgentJobFence fence, AnalysisAcceptanceRequest request,
        CancellationToken cancellationToken)
    {
        var gate = await CheckGenerationAsync(fence, request.ReportId, request.CandidateRef,
            request.GenerationCall, request.GenerationRequest, cancellationToken);
        if (gate.Result.Status != "review-required" || gate.Input is not { } input)
        {
            return gate;
        }

        // Review cannot override a failed or revoked deterministic authorization.
        if (!request.HasReview ||
            await reviews.ReadAsync(fence, request.CandidateRef, request.ReviewRef!, request.ReviewCall!.Value,
                cancellationToken) is not { } stored ||
            ReportReviewBinding.Verify(stored, input.Input.InputJson, request.ReviewRequest!, input.ModelInputJson) is not { } review ||
            await jobs.ReadLeasedContextAsync(fence, cancellationToken) is null)
        {
            return InvalidContext();
        }

        var result = new AnalysisValidationResult(review.Verdict switch
        {
            "pass" => "review-passed",
            "needs_correction" => "needs-correction",
            _ => "rejected"
        }, [], Review: review);
        if ((result.Status == "rejected" || result.Status == "needs-correction" && gate.Generation!.Revision > 1) &&
            !await acceptance.RecordRejectionAsync(fence, request, input, result, cancellationToken))
        {
            return InvalidContext();
        }

        return new(result, input, gate.Generation);
    }

    private static Gate InvalidContext() =>
        new(new("rejected", [new("DV-04", "/", "unverified-generation-or-review-context", true)]));
}
