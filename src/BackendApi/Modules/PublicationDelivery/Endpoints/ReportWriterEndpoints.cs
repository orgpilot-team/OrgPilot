using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal static class ReportWriterEndpoints
{
    internal static void MapReportWriter(this WebApplication app)
    {
        var group = app.MapGroup("/internal/agent-jobs/report-writer").ExcludeFromDescription().AllowAnonymous();
        group.MapPost("/input", async (ReportAnalysisEndpoints.AnalysisInputRequest request,
            ReportWriterService writer, HttpContext http, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (request.Fence is not { } fence || !ReportAnalysisEndpoints.Valid(fence, request.ReportId))
            {
                return Results.BadRequest();
            }

            var input = await writer.PrepareAsync(fence, request.ReportId!, cancellationToken);
            return input is null ? Results.NotFound() : Results.Ok(new
            {
                input_json = input.InputJson, context_hash = input.ContextHash
            });
        });
        group.MapPost("/prepare-review", async (ReportAnalysisEndpoints.AnalysisReviewRequest request,
            ReportWriterService writer, HttpContext http, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (request.Fence is not { } fence || !ReportAnalysisEndpoints.Valid(fence, request.ReportId) ||
                string.IsNullOrWhiteSpace(request.CandidateRef) || request.GenerationCall == Guid.Empty ||
                string.IsNullOrWhiteSpace(request.GenerationRequest))
            {
                return Results.BadRequest();
            }

            var gate = await writer.PrepareReviewAsync(fence, request.ReportId!, request.CandidateRef,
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
        });
        group.MapPost("/accept", async (ReportAnalysisEndpoints.AnalysisAcceptRequest request,
            ReportWriterService writer, HttpContext http, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!ReportAnalysisEndpoints.ValidAcceptance(request, out var fence, out var acceptance)
                || !acceptance.HasReview)
            {
                return Results.BadRequest();
            }

            var accepted = await writer.AcceptAsync(fence, acceptance, cancellationToken);
            return accepted is null ? Results.Conflict() : Results.Ok(new
            {
                block_ref = accepted.BlockRef, validation_receipt_ref = accepted.ValidationReceiptRef
            });
        });
        group.MapPost("/prepare-correction", async (ReportAnalysisEndpoints.AnalysisAcceptRequest request,
            ReportWriterService writer, HttpContext http, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (!ReportAnalysisEndpoints.ValidAcceptance(request, out var fence, out var acceptance))
            {
                return Results.BadRequest();
            }

            var plan = await writer.PrepareCorrectionAsync(fence, acceptance, cancellationToken);
            return plan is null ? Results.Conflict() : Results.Ok(new
            {
                receipt_ref = plan.ReceiptRef, revision = plan.Revision,
                predecessor_ref = plan.PredecessorRef, prompt = plan.Prompt
            });
        });
    }
}
