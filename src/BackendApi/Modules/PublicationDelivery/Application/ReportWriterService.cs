using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class ReportWriterService(IAgentJobRepository jobs, AgentReportEvidenceService evidence,
    ReportEvidenceService metrics, PostgreSqlReportWriterStore store, PostgreSqlReportGenerationStore generations,
    PostgreSqlReportReviewStore reviews, WriterEvidenceAuthorization writerEvidence)
{
    private sealed record AuthorizedWriter(StoredAnalysisInput Input, Guid EvidenceReceipt);

    internal async Task<StoredAnalysisInput?> PrepareAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken) =>
        (await AuthorizeAsync(fence, reportId, cancellationToken))?.Input;

    internal async Task<AnalysisValidationResult> PrepareReviewAsync(AgentJobFence fence, string reportId,
        string candidateRef, Guid callId, string request, CancellationToken cancellationToken)
    {
        var context = await AuthorizeAsync(fence, reportId, cancellationToken);
        var generation = await generations.ReadAsync(fence, candidateRef, callId, cancellationToken);
        if (context is null || generation?.JobType != "WriteManagerReport" ||
            ReportGenerationBinding.Verify(generation, context.Input.InputJson, context.Input.ContextHash, request)
                is not { } gate)
        {
            return new("rejected", [new("DV-04", "/", "unverified-generation-or-review-context", true)]);
        }

        if (gate.Issues.Count != 0)
        {
            return new(generation.Revision == 1 && gate.Issues.All(issue => !issue.HardRejection)
                ? "needs-correction" : "rejected", gate.Issues);
        }

        return new("review-required", [],
            ReportSemanticReviewBuilder.ForWriter(candidateRef, context.Input.InputJson, generation.CandidatePayload));
    }

    internal async Task<AcceptedAnalysis?> AcceptAsync(AgentJobFence fence, AnalysisAcceptanceRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.HasReview || await AuthorizeAsync(fence, request.ReportId, cancellationToken) is not { } context ||
            await generations.ReadAsync(fence, request.CandidateRef, request.GenerationCall, cancellationToken)
                is not { JobType: "WriteManagerReport" } generation ||
            ReportGenerationBinding.Verify(generation, context.Input.InputJson, context.Input.ContextHash,
                request.GenerationRequest) is not { Issues.Count: 0 })
        {
            return null;
        }

        var review = await reviews.ReadAsync(fence, request.CandidateRef, request.ReviewRef!,
            request.ReviewCall!.Value, cancellationToken);
        if (review is null || review.CandidateHash != generation.CandidateHash ||
            ReportReviewBinding.Verify(review, context.Input.InputJson, request.ReviewRequest!)
                is not { Verdict: "pass", FindingsJson: "[]" })
        {
            return null;
        }

        return await store.AcceptAsync(fence, context.EvidenceReceipt, request, context.Input.ContextHash,
            cancellationToken);
    }

    internal async Task<AnalysisCorrectionPlan?> PrepareCorrectionAsync(AgentJobFence fence,
        AnalysisAcceptanceRequest request, CancellationToken cancellationToken)
    {
        if (await AuthorizeAsync(fence, request.ReportId, cancellationToken) is not { } context ||
            await generations.ReadAsync(fence, request.CandidateRef, request.GenerationCall, cancellationToken)
                is not { JobType: "WriteManagerReport", Revision: 1 } generation ||
            ReportGenerationBinding.Verify(generation, context.Input.InputJson, context.Input.ContextHash,
                request.GenerationRequest) is not { } verified)
        {
            return null;
        }

        BoundReview? review = null;
        string? reviewInput = null;
        if (request.HasReview)
        {
            if (verified.Issues.Count != 0 ||
                await reviews.ReadAsync(fence, request.CandidateRef, request.ReviewRef!, request.ReviewCall!.Value,
                    cancellationToken) is not { } stored || stored.CandidateHash != generation.CandidateHash ||
                ReportReviewBinding.Verify(stored, context.Input.InputJson, request.ReviewRequest!)
                    is not { Verdict: "needs_correction" } approved)
            {
                return null;
            }

            review = approved;
            reviewInput = ReportSemanticReviewBuilder.ForWriter(request.CandidateRef, context.Input.InputJson,
                generation.CandidatePayload);
        }

        var prompt = ReportCorrectionPrompt.ForWriter(verified.Issues, review, reviewInput);
        return prompt is null ? null : await store.PrepareCorrectionAsync(fence, context.EvidenceReceipt,
            request, context.Input.ContextHash, verified.Issues, prompt, cancellationToken);
    }

    private async Task<AuthorizedWriter?> AuthorizeAsync(AgentJobFence fence, string reportId,
        CancellationToken cancellationToken)
    {
        if (await jobs.ReadLeasedContextAsync(fence, cancellationToken) is not { JobType: "WriteManagerReport" } job)
        {
            return null;
        }

        var read = await evidence.ReadAsync(fence, reportId, cancellationToken);
        if (!ReportWriterProjection.Matches(job, read))
        {
            return null;
        }

        var insights = await store.ReadInsightsAsync(fence, read.QueryId, cancellationToken);
        var authorizedEvidence = await writerEvidence.VerifyAsync(job.Context, read, insights, fence, cancellationToken);
        var projection = ReportWriterProjection.Build(job, read, authorizedEvidence.Insights,
            authorizedEvidence.AdditionalNumbers);
        if (projection is null)
        {
            return null;
        }

        var queryIds = projection.Metrics.Select(metric => (metric.ScopeId, metric.QueryId)).Distinct().ToArray();
        if (queryIds.Length > 0 && !await metrics.VerifyReportQueriesForActorAsync(new(job.Context.ActorId),
            projection.Evidence.Snapshot, queryIds, cancellationToken))
        {
            return null;
        }

        var input = await store.StoreInputAsync(fence, read.QueryId, projection.InputJson, cancellationToken);
        return input is null ? null : new(input, read.QueryId);
    }
}
