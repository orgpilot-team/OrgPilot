using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal static class ProductPriorityEndpoints
{
    internal static void MapProductPriority(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/configuration/priority")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapPost("/preview", (PriorityPreviewRequest request, HttpContext http, IAntiforgery antiforgery,
            ProductPriorityService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, async login => Results.Ok(await service.PreviewAsync(login, request,
                cancellationToken)))).WithName("PreviewManagerPriority").Produces<PriorityPreview>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/confirm", (PriorityConfirmRequest request, HttpContext http, IAntiforgery antiforgery,
            ProductPriorityService service, CancellationToken cancellationToken) =>
            WriteAsync(http, antiforgery, async login =>
            {
                await service.ConfirmAsync(login, request, cancellationToken);
                return Results.NoContent();
            })).WithName("ConfirmManagerPriority").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
    }

    internal static async Task<IResult> WriteAsync(HttpContext http, IAntiforgery antiforgery,
        Func<VerifiedLogin, Task<IResult>> apply)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!await antiforgery.IsRequestValidAsync(http) || ProductLogin.ReadLogin(http.User) is not { } login)
        {
            return Results.StatusCode(403);
        }

        try
        {
            return await apply(login);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.StatusCode(403);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest();
        }
        catch (InvalidOperationException)
        {
            return Results.Conflict(new ProductCommandError("configuration_conflict"));
        }
        catch (InvalidDataException)
        {
            return Results.Conflict(new ProductCommandError("configuration_conflict"));
        }
        catch (PostgresException exception) when (exception.SqlState is PostgresErrorCodes.SerializationFailure
            or PostgresErrorCodes.UniqueViolation)
        {
            return Results.Conflict(new ProductCommandError("configuration_conflict"));
        }
    }
}
