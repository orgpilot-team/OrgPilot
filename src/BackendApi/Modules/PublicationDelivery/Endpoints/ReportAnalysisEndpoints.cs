using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// Internal-only HTTP adapter under Doc 04's approved private network trust
// boundary. The lease is checked by the existing Backend use cases. None of
// these DTOs accepts an actor, scope, source data, or model-authored verdict.
internal static class ReportAnalysisEndpoints
{
    internal static void MapReportAnalysis(this WebApplication app)
    {
        var group = app.MapGroup("/internal/agent-jobs/report-analysis")
            .ExcludeFromDescription().AllowAnonymous();
        group.MapPost("/input", ReadInputAsync);
        group.MapPost("/selection-context", ReadSelectionContextAsync);
        group.MapPost("/apply-selection", ApplySelectionAsync);
        group.MapPost("/seal-input", SealInputAsync);
        group.MapPost("/prepare-review", PrepareReviewAsync);
        group.MapPost("/accept", AcceptAsync);
        group.MapPost("/prepare-correction", PrepareCorrectionAsync);
    }

    private static async Task<IResult> ReadInputAsync(AnalysisInputRequest request,
        ReportAnalysisContextService contexts, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (request.Fence is not { } fence || !Valid(fence, request.ReportId))
        {
            return Results.BadRequest();
        }

        var input = await contexts.PrepareAsync(fence, request.ReportId!, cancellationToken);
        return input is null ? Results.NotFound() : Results.Ok(new
        {
            input_json = input.InputJson, context_hash = input.ContextHash
        });
    }

    private static async Task<IResult> ReadSelectionContextAsync(AnalysisSelectionRequest request,
        ReportSupplementaryEvidenceService supplementary, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (request.Fence is not { } fence || !Valid(fence, request.ReportId) || request.Ordinal <= 0)
        {
            return Results.BadRequest();
        }

        var input = await supplementary.PrepareSelectionAsync(fence, request.ReportId!, request.Ordinal, cancellationToken);
        return input is null ? Results.NotFound() : Results.Ok(new
        {
            model_input_json = input.ModelInputJson, maximum_requests = input.MaximumRequests
        });
    }

    private static async Task<IResult> ApplySelectionAsync(AnalysisSelectionCall request,
        ReportSupplementaryEvidenceService supplementary, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (request.Fence is not { } fence || !Valid(fence, request.ReportId) || request.Ordinal <= 0 ||
            request.CallId == Guid.Empty || string.IsNullOrWhiteSpace(request.RequestJson))
        {
            return Results.BadRequest();
        }

        var result = await supplementary.ApplySelectionAsync(fence, request.ReportId!, request.Ordinal,
            request.CallId, request.RequestJson, cancellationToken);
        return result is null ? Results.Conflict() : Results.Ok(new
        {
            status = result.Status, result_json = result.ResultJson
        });
    }

    private static async Task<IResult> SealInputAsync(AnalysisInputRequest request,
        ReportSupplementaryEvidenceService supplementary, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (request.Fence is not { } fence || !Valid(fence, request.ReportId))
        {
            return Results.BadRequest();
        }

        var input = await supplementary.SealRetainedAsync(fence, request.ReportId!, cancellationToken);
        return input?.ModelInputJson is not { } modelInput ? Results.Conflict() : Results.Ok(new
        {
            input_json = modelInput, context_hash = input.ContextHash
        });
    }

    private static async Task<IResult> PrepareReviewAsync(AnalysisReviewRequest request,
        ReportAnalysisValidator validator, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (request.Fence is not { } fence || !Valid(fence, request.ReportId) ||
            string.IsNullOrWhiteSpace(request.CandidateRef) || request.GenerationCall == Guid.Empty ||
            string.IsNullOrWhiteSpace(request.GenerationRequest))
        {
            return Results.BadRequest();
        }

        var gate = await validator.PrepareReviewAsync(fence, request.ReportId!, request.CandidateRef,
            request.GenerationCall, request.GenerationRequest, cancellationToken);
        return Results.Ok(new
        {
            status = gate.Status, review_input = gate.ReviewInput,
            issues = gate.Issues.Select(issue => new
            {
                rule_id = issue.RuleId, field_path = issue.FieldPath,
                code = issue.Code, hard_rejection = issue.HardRejection
            })
        });
    }

    private static async Task<IResult> AcceptAsync(AnalysisAcceptRequest request,
        ReportAnalysisValidator validator, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!ValidAcceptance(request, out var fence, out var acceptance)) return Results.BadRequest();

        var accepted = await validator.AcceptAsync(fence, acceptance, cancellationToken);
        return accepted is null ? Results.Conflict() : Results.Ok(new
        {
            block_ref = accepted.BlockRef, validation_receipt_ref = accepted.ValidationReceiptRef
        });
    }

    private static async Task<IResult> PrepareCorrectionAsync(AnalysisAcceptRequest request,
        ReportAnalysisValidator validator, HttpContext http, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!ValidAcceptance(request, out var fence, out var acceptance)) return Results.BadRequest();
        var plan = await validator.PrepareCorrectionAsync(fence, acceptance, cancellationToken);
        return plan is null ? Results.Conflict() : Results.Ok(new
        {
            receipt_ref = plan.ReceiptRef, revision = plan.Revision,
            predecessor_ref = plan.PredecessorRef, prompt = plan.Prompt
        });
    }

    internal static bool ValidAcceptance(AnalysisAcceptRequest request, out AgentJobFence fence,
        out AnalysisAcceptanceRequest acceptance)
    {
        fence = request.Fence!;
        acceptance = request.Acceptance!;
        return fence is not null && acceptance is not null && Valid(fence, acceptance.ReportId)
            && !string.IsNullOrWhiteSpace(acceptance.CandidateRef) && acceptance.GenerationCall != Guid.Empty
            && !string.IsNullOrWhiteSpace(acceptance.GenerationRequest)
            && (acceptance.HasReview || acceptance.HasNoReview)
            && (!acceptance.HasReview || (!string.IsNullOrWhiteSpace(acceptance.ReviewRef)
                && acceptance.ReviewCall != Guid.Empty && !string.IsNullOrWhiteSpace(acceptance.ReviewRequest)));
    }

    internal static bool Valid(AgentJobFence fence, string? reportId) =>
        !string.IsNullOrWhiteSpace(fence.JobId) && fence.AttemptNumber > 0 &&
        fence.LeaseToken != Guid.Empty && !string.IsNullOrWhiteSpace(reportId) && reportId.Length <= 200;

    internal sealed record AnalysisInputRequest(AgentJobFence? Fence, string? ReportId);
    internal sealed record AnalysisSelectionRequest(AgentJobFence? Fence, string? ReportId, int Ordinal);
    internal sealed record AnalysisSelectionCall(AgentJobFence? Fence, string? ReportId, int Ordinal,
        Guid CallId, string? RequestJson);
    internal sealed record AnalysisReviewRequest(AgentJobFence? Fence, string? ReportId,
        string? CandidateRef, Guid GenerationCall, string? GenerationRequest);
    internal sealed record AnalysisAcceptRequest(AgentJobFence? Fence, AnalysisAcceptanceRequest? Acceptance);
}
