using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static class QuestionEndpoints
{
    internal static void MapManagerQuestions(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/questions")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapPost("/", SubmitAsync).WithName("SubmitManagerQuestion")
            .Produces<QuestionAdmissionView>(202).Produces<ProductCommandError>(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapGet("/history", HistoryAsync).WithName("GetManagerQuestionHistory")
            .Produces<QuestionHistoryPage>().Produces<ProductCommandError>(400).Produces(401).Produces(403);
        group.MapGet("/{jobId}", StatusAsync).WithName("GetManagerQuestionStatus")
            .Produces<QuestionStatusView>().Produces(401).Produces(403).Produces(404);
    }

    internal static void MapQuestionRuntime(this WebApplication app)
    {
        var group = app.MapGroup("/internal/agent-jobs/questions")
            .ExcludeFromDescription().AllowAnonymous();
        group.MapPost("/input", InputAsync);
        group.MapPost("/accept", AcceptAsync);
    }

    private static async Task<IResult> SubmitAsync(ManagerQuestionRequest request, HttpContext http,
        IAntiforgery antiforgery, DecisionFollowUpService actors, InteractiveQuestionService questions,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!await antiforgery.IsRequestValidAsync(http) ||
            await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), cancellationToken) is not { } actor)
        {
            return Results.StatusCode(403);
        }

        try
        {
            var jobId = await questions.SubmitAsync(actor, request, cancellationToken);
            return Results.Accepted(value: new QuestionAdmissionView(jobId));
        }
        catch (QuestionSnapshotConflictException)
        {
            return Results.Conflict(new ProductCommandError("projection_changed"));
        }
        catch (UnauthorizedAccessException)
        {
            return Results.StatusCode(403);
        }
        catch (InvalidOperationException)
        {
            return Results.BadRequest(new ProductCommandError("invalid_question"));
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.InvalidParameterValue
            or PostgresErrorCodes.UniqueViolation)
        {
            return Results.Conflict(new ProductCommandError("question_conflict"));
        }
    }

    private static async Task<IResult> HistoryAsync(DateTimeOffset? beforeCreatedAt, string? beforeJobId, int? limit,
        HttpContext http, DecisionFollowUpService actors, InteractiveQuestionService questions, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
            return Results.StatusCode(403);
        try { return Results.Ok(await questions.ReadHistoryAsync(actor, beforeCreatedAt, beforeJobId, limit, token)); }
        catch (ArgumentException) { return Results.BadRequest(new ProductCommandError("invalid_history_cursor")); }
    }

    private static async Task<IResult> StatusAsync(string jobId, HttpContext http, DecisionFollowUpService actors,
        InteractiveQuestionService questions, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var actor = await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), cancellationToken);
        if (actor is null)
        {
            return Results.StatusCode(403);
        }

        var status = await questions.ReadStatusAsync(actor, jobId, cancellationToken);
        return status is null ? Results.NotFound() : Results.Ok(status);
    }

    private static async Task<IResult> InputAsync(QuestionInputRequest request, HttpContext http,
        InteractiveQuestionService questions, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!Valid(request.Fence))
        {
            return Results.BadRequest();
        }

        var input = await questions.InputAsync(request.Fence!, cancellationToken);
        return input is null ? Results.NotFound() : Results.Ok(new
        {
            question_id = input.QuestionId, text = input.Text, mode = input.Mode, resource = input.Resource,
            scope_id = input.ScopeId, measure = input.Measure, cutoff = input.Cutoff,
            chart_intent = input.ChartIntent is { } intent ? new
            {
                type = intent.Type, measure_ref = intent.MeasureRef, @from = intent.From, through = intent.Through,
                grouping = intent.Grouping, include_comparison = intent.IncludeComparison, include_target = intent.IncludeTarget
            } : null,
            document = input.Document is { } document ? new
            {
                job_id = document.JobId, receipt_ref = document.ReceiptRef,
                validation_receipt_ref = document.ValidationReceiptRef, fragments = document.Fragments
            } : null,
            registered_metrics = input.RegisteredMetrics is { } catalog ? new
            {
                items = catalog.Items.Select(item => new
                {
                    measure = item.Measure,
                    label = item.Label,
                    unit = item.Unit
                }).ToArray(),
                truncated = catalog.Truncated
            } : null
        });
    }

    private static async Task<IResult> AcceptAsync(QuestionAcceptRequest request, HttpContext http,
        InteractiveQuestionService questions, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!Valid(request.Fence) || !DecisionFollowUpPolicy.HasText(request.CandidateRef, 200))
        {
            return Results.BadRequest();
        }

        try
        {
            var result = await questions.AcceptAsync(request.Fence!, request.CandidateRef!, cancellationToken);
            return result is null ? Results.Conflict() : Results.Ok(new
            {
                result_ref = result.ResultRef, validation_receipt_ref = result.ValidationReceiptRef
            });
        }
        catch (InvalidDataException)
        {
            return Results.Conflict();
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.InvalidParameterValue
            or PostgresErrorCodes.ObjectNotInPrerequisiteState)
        {
            return Results.Conflict();
        }
    }

    private static bool Valid(AgentJobFence? fence) =>
        fence is { AttemptNumber: > 0 } && fence.LeaseToken != Guid.Empty &&
        DecisionFollowUpPolicy.HasText(fence.JobId, 200);

    internal sealed record QuestionInputRequest(AgentJobFence? Fence);

    internal sealed record QuestionAcceptRequest(AgentJobFence? Fence, string? CandidateRef);
}
