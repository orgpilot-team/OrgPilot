using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static class DocumentEndpoints
{
    internal static void MapManagerDocuments(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/documents")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapPost("/", SubmitAsync).WithName("SubmitManagerDocument")
            .Accepts<DocumentUploadForm>("multipart/form-data")
            .Produces<DocumentAdmission>(202).Produces(400).Produces(401).Produces(403)
            .Produces<ProductCommandError>(409).Produces<DocumentAdmission>(422);
        group.MapGet("/{jobId}", StatusAsync).WithName("GetManagerDocumentStatus")
            .Produces<DocumentStatusView>().Produces(401).Produces(403).Produces(404);
        group.MapPost("/{jobId}/revise", ReviseAsync).WithName("ReviseManagerDocument")
            .Produces<DocumentAdmission>(202).Produces(400).Produces(401).Produces(403)
            .Produces<ProductCommandError>(409).Produces<DocumentAdmission>(422);
        group.MapPost("/{jobId}/adopt", AdoptAsync).WithName("AdoptManagerDocument")
            .Produces(204).Produces(400).Produces(401).Produces(403)
            .Produces<ProductCommandError>(409).Produces<ProductCommandError>(422);
    }

    internal static void MapDocumentRuntime(this WebApplication app)
    {
        var group = app.MapGroup("/internal/agent-jobs/documents").ExcludeFromDescription().AllowAnonymous();
        group.MapPost("/input", InputAsync);
        group.MapPost("/accept", AcceptAsync);
    }

    private static async Task<IResult> SubmitAsync(HttpContext http, IAntiforgery antiforgery,
        DecisionFollowUpService actors, DocumentProcessingRunner documents, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!await antiforgery.IsRequestValidAsync(http) ||
            await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
        {
            return Results.StatusCode(403);
        }

        if (!http.Request.HasFormContentType ||
            http.Request.ContentLength is not { } length ||
            length > documents.ParsePolicy().MaximumBytes + 32768L)
        {
            return Results.BadRequest();
        }

        try
        {
            var form = await http.Request.ReadFormAsync(token);
            if (form.Files.Count != 1)
            {
                return Results.BadRequest();
            }

            var result = await documents.SubmitAsync(actor, form["requestId"].ToString(), form["reportId"].ToString(),
                form["text"].ToString(), form.Files[0], token);
            return result.JobId is null ? Results.UnprocessableEntity(result) : Results.Accepted(value: result);
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or
            UnauthorizedAccessException or PostgresException)
        {
            return Failure(exception);
        }
    }

    private static async Task<IResult> StatusAsync(string jobId, HttpContext http, DecisionFollowUpService actors,
        DocumentProcessingRunner documents, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        var actor = await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token);
        if (actor is null)
        {
            return Results.StatusCode(403);
        }

        var result = await documents.StatusAsync(actor, jobId, token);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    private static async Task<IResult> ReviseAsync(string jobId, RevisionRequest request, HttpContext http,
        IAntiforgery antiforgery, DecisionFollowUpService actors, DocumentProcessingRunner documents,
        CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!await antiforgery.IsRequestValidAsync(http) ||
            await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
        {
            return Results.StatusCode(403);
        }

        try
        {
            var result = await documents.ReviseAsync(actor, jobId, request.RequestId ?? "", request.Feedback ?? "", token);
            return result.JobId is null ? Results.UnprocessableEntity(result) : Results.Accepted(value: result);
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or
            UnauthorizedAccessException or PostgresException)
        {
            return Failure(exception);
        }
    }

    private static async Task<IResult> AdoptAsync(string jobId, AdoptRequest request, HttpContext http,
        IAntiforgery antiforgery, DecisionFollowUpService actors, DocumentProcessingRunner documents,
        CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!await antiforgery.IsRequestValidAsync(http) ||
            await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
        {
            return Results.StatusCode(403);
        }

        try
        {
            await documents.AdoptAsync(actor, jobId, request.ExpectedCardVersion, actors, token);
            return Results.NoContent();
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or
            UnauthorizedAccessException or PostgresException)
        {
            return Failure(exception);
        }
    }

    private static async Task<IResult> InputAsync(RuntimeRequest request, HttpContext http,
        DocumentProcessingRunner documents, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!Valid(request.Fence))
        {
            return Results.BadRequest();
        }

        var input = await documents.InputAsync(request.Fence!, token);
        return input is null ? Results.NotFound() : Results.Ok(new { model_input_json = input });
    }

    private static async Task<IResult> AcceptAsync(RuntimeRequest request, HttpContext http,
        DocumentProcessingRunner documents, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!Valid(request.Fence) || !DecisionFollowUpPolicy.HasText(request.CandidateRef, 200) ||
            !DecisionFollowUpPolicy.HasText(request.ModelRequest, 262144))
        {
            return Results.BadRequest();
        }

        try
        {
            var result = await documents.AcceptAsync(request.Fence!, request.CandidateRef!, request.ModelRequest!, token);
            return result is null ? Results.Conflict() : Results.Ok(new
            {
                result_ref = result.ResultRef, validation_receipt_ref = result.ValidationReceiptRef
            });
        }
        catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or
            UnauthorizedAccessException or PostgresException)
        {
            return Failure(exception);
        }
    }

    private static bool Valid(AgentJobFence? fence) => fence is { AttemptNumber: > 0 } &&
        fence.LeaseToken != Guid.Empty && DecisionFollowUpPolicy.HasText(fence.JobId, 200);

    private static IResult Failure(Exception exception) => exception switch
    {
        UnauthorizedAccessException => Results.StatusCode(403),
        InvalidDataException => Results.UnprocessableEntity(new ProductCommandError("invalid_document")),
        _ => Results.Conflict(new ProductCommandError("document_conflict"))
    };

    internal sealed record RevisionRequest(string? RequestId, string? Feedback);
    internal sealed record AdoptRequest(int? ExpectedCardVersion);
    internal sealed record RuntimeRequest(AgentJobFence? Fence, string? CandidateRef = null, string? ModelRequest = null);
}
