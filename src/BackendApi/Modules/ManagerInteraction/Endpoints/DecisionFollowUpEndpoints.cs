using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static class DecisionFollowUpEndpoints
{
    internal static void MapDecisionFollowUp(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/decisions")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapGet("/", async (bool? includeHomeImpact, string? expectedSnapshotId, HttpContext http,
            IAntiforgery antiforgery, DecisionFollowUpService service, DecisionImpactService impact,
            IDashboardEvidencePort evidence, CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var actor = await service.ResolveActorAsync(ProductLogin.ReadLogin(http.User), cancellationToken);
            if (actor is null)
            {
                return Results.StatusCode(403);
            }
            var projection = includeHomeImpact == true ? await evidence.ReadLatestProjectionAsync(cancellationToken) : null;
            if (includeHomeImpact == true && expectedSnapshotId is not null && projection?.Snapshot.Id != expectedSnapshotId)
            {
                return Results.Conflict(new ProductCommandError("projection_changed"));
            }
            return Results.Ok(new DecisionWorklistResponse(
                await service.ReadAsync(actor, cancellationToken, includeHomeImpact == true ? impact : null, projection),
                antiforgery.GetAndStoreTokens(http).RequestToken, !service.IsReplayPinned));
        }).WithName("GetDecisionWorklist").Produces<DecisionWorklistResponse>().Produces(401).Produces(403)
            .Produces<ProductCommandError>(409);
        group.MapGet("/{id:guid}", async (Guid id, HttpContext http, DecisionFollowUpService service,
            DocumentProcessingRunner documents, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (await service.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
            {
                return Results.StatusCode(403);
            }
            return await service.ReadDetailsAsync(actor, id, documents.ReadDecisionSourceAsync, token) is { } detail
                ? Results.Ok(detail) : Results.NotFound();
        }).WithName("GetDecisionDetails").Produces<DecisionDetailsResponse>().Produces(401).Produces(403).Produces(404);
        group.MapGet("/{id:guid}/impact", ReadImpactAsync).WithName("GetDecisionImpact")
            .Produces<DecisionImpactResponse>().Produces<ProductCommandError>(400).Produces(401).Produces(403)
            .Produces(404).Produces<ProductCommandError>(409);
        group.MapPost("/", (DecisionDraft request, HttpContext http, IAntiforgery antiforgery,
            DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.ProposeAsync(actor, request, cancellationToken),
                cancellationToken)).WithName("ProposeDecision").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/from-report", (AdoptReportDecisionRequest request, HttpContext http, IAntiforgery antiforgery,
            DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.AdoptProposalAsync(actor, request, cancellationToken),
                cancellationToken)).WithName("AdoptReportDecision").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/signals/close", (SignalDispositionRequest request, HttpContext http,
            IAntiforgery antiforgery, DecisionFollowUpService service, SignalDispositionService dispositions,
            CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => dispositions.ApplyAsync(actor, request,
                SignalDispositionAction.Close, cancellationToken), cancellationToken)).WithName("CloseSignal").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/signals/refer", (SignalDispositionRequest request, HttpContext http,
            IAntiforgery antiforgery, DecisionFollowUpService service, SignalDispositionService dispositions,
            CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => dispositions.ApplyAsync(actor, request,
                SignalDispositionAction.Refer, cancellationToken), cancellationToken)).WithName("ReferSignal").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/{id:guid}/review", (Guid id, DecisionReviewRequest request, HttpContext http,
            IAntiforgery antiforgery, DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.ReviewAsync(actor, id, request, cancellationToken),
                cancellationToken)).WithName("ReviewDecision").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/{id:guid}/tasks/{taskId:guid}", (Guid id, Guid taskId, DecisionTaskUpdate request,
            HttpContext http, IAntiforgery antiforgery, DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.RecordAsync(actor, id, taskId, request,
                cancellationToken), cancellationToken)).WithName("UpdateDecisionTask").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
    }

    private static async Task<IResult> ReadImpactAsync(Guid id, string? expectedSnapshotId, string? assessmentId,
        HttpContext http, DecisionFollowUpService actors, DecisionImpactService impacts, IDashboardEvidencePort evidence,
        CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
        {
            return Results.StatusCode(403);
        }
        if (actors.IsReplayPinned) return Results.NotFound();

        if (assessmentId is not null && (!DecisionFollowUpPolicy.HasText(assessmentId, 100) || expectedSnapshotId is null))
        {
            return Results.BadRequest(new ProductCommandError("assessment_requires_snapshot"));
        }
        var current = await evidence.ReadLatestProjectionAsync(token);
        if (expectedSnapshotId is not null && current?.Snapshot.Id != expectedSnapshotId)
        {
            return Results.Conflict(new ProductCommandError("projection_changed"));
        }
        return await impacts.ReadAsync(actor, id, current, assessmentId, token) is { } impact
            ? Results.Ok(impact) : Results.NotFound();
    }

    private static async Task<IResult> WriteAsync(HttpContext http, IAntiforgery antiforgery,
        DecisionFollowUpService service, Func<DecisionActor, Task> apply, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (service.IsReplayPinned || !await antiforgery.IsRequestValidAsync(http) ||
            await service.ResolveActorAsync(ProductLogin.ReadLogin(http.User), cancellationToken) is not { } actor)
        {
            return Results.StatusCode(403);
        }

        try
        {
            await apply(actor);
            return Results.NoContent();
        }
        catch (UnauthorizedAccessException)
        {
            return Results.StatusCode(403);
        }
        catch (InvalidOperationException)
        {
            return Results.Conflict(new ProductCommandError("decision_update_conflict"));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Results.Conflict(new ProductCommandError("decision_operation_conflict"));
        }
    }
}
