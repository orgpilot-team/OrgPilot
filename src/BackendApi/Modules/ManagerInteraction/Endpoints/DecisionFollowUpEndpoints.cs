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
        group.MapGet("/", async (HttpContext http, IAntiforgery antiforgery, DecisionFollowUpService service,
            CancellationToken cancellationToken) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var actor = await service.ResolveActorAsync(ProductLogin.ReadLogin(http.User), cancellationToken);
            return actor is null ? Results.StatusCode(403) : Results.Ok(new
            {
                worklist = await service.ReadAsync(actor, cancellationToken),
                antiforgeryToken = antiforgery.GetAndStoreTokens(http).RequestToken
            });
        });
        group.MapPost("/", (DecisionDraft request, HttpContext http, IAntiforgery antiforgery,
            DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.ProposeAsync(actor, request, cancellationToken),
                cancellationToken));
        group.MapPost("/from-report", (AdoptReportDecisionRequest request, HttpContext http, IAntiforgery antiforgery,
            DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.AdoptProposalAsync(actor, request, cancellationToken),
                cancellationToken));
        group.MapPost("/signals/close", (SignalDispositionRequest request, HttpContext http,
            IAntiforgery antiforgery, DecisionFollowUpService service, SignalDispositionService dispositions,
            CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => dispositions.ApplyAsync(actor, request,
                SignalDispositionAction.Close, cancellationToken), cancellationToken));
        group.MapPost("/signals/refer", (SignalDispositionRequest request, HttpContext http,
            IAntiforgery antiforgery, DecisionFollowUpService service, SignalDispositionService dispositions,
            CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => dispositions.ApplyAsync(actor, request,
                SignalDispositionAction.Refer, cancellationToken), cancellationToken));
        group.MapPost("/{id:guid}/review", (Guid id, DecisionReviewRequest request, HttpContext http,
            IAntiforgery antiforgery, DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.ReviewAsync(actor, id, request, cancellationToken),
                cancellationToken));
        group.MapPost("/{id:guid}/tasks/{taskId:guid}", (Guid id, Guid taskId, DecisionTaskUpdate request,
            HttpContext http, IAntiforgery antiforgery, DecisionFollowUpService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, service, actor => service.RecordAsync(actor, id, taskId, request,
                cancellationToken), cancellationToken));
    }

    private static async Task<IResult> WriteAsync(HttpContext http, IAntiforgery antiforgery,
        DecisionFollowUpService service, Func<DecisionActor, Task> apply, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!await antiforgery.IsRequestValidAsync(http) ||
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
            return Results.Conflict(new { code = "decision_update_conflict" });
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return Results.Conflict(new { code = "decision_operation_conflict" });
        }
    }
}
