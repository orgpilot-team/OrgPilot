using Microsoft.AspNetCore.Antiforgery;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

internal static class ProductManagementEndpoints
{
    internal static void MapProductManagement(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/configuration/management")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme).RequireAuthenticatedUser());
        group.MapGet("/organization", (HttpContext http, ProductManagementReadService service, CancellationToken token) =>
            ReadAsync(http, async login => Results.Ok(await service.OrganizationAsync(login, token))))
            .WithName("GetManagementOrganization").Produces<ManagementOrganizationView>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapGet("/kpis", (string mode, string? after, int? limit, string? expectedVersion,
            HttpContext http, ProductManagementReadService service, CancellationToken token) =>
            ReadAsync(http, async login => Results.Ok(await service.CatalogAsync(login, mode, after, limit, expectedVersion, token))))
            .WithName("GetManagementKpis").Produces<ManagementKpiPage>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapGet("/visualization", (string kpiId, string entityId, HttpContext http,
            ProductVisualizationService service, CancellationToken token) =>
            ReadAsync(http, async login => Results.Ok(await service.ReadAsync(login, kpiId, entityId, token))))
            .WithName("GetSharedKpiVisualization").Produces<SharedVisualizationSetting>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/visualization/preview", (VisualizationPreviewCommand request, HttpContext http,
            IAntiforgery antiforgery, ProductVisualizationService service, CancellationToken token) =>
            ProductPriorityEndpoints.WriteAsync(http, antiforgery, async login => Results.Ok(await service.PreviewAsync(login, request, token))))
            .WithName("PreviewSharedKpiVisualization").Produces<VisualizationPreviewView>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/visualization/confirm", (ManagementConfirmationCommand request, HttpContext http,
            IAntiforgery antiforgery, ProductVisualizationService service, CancellationToken token) =>
            ProductPriorityEndpoints.WriteAsync(http, antiforgery, async login =>
            {await service.ConfirmAsync(login, request, token);return Results.NoContent();}))
            .WithName("ConfirmSharedKpiVisualization").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/kpi/sql-preview", (NativeSqlPreviewCommand request, HttpContext http,
            IAntiforgery antiforgery, ProductNativePreviewService service, CancellationToken token) =>
            ProductPriorityEndpoints.WriteAsync(http, antiforgery, async login => Results.Ok(await service.PreviewAsync(login, request, token))))
            .WithName("PreviewNativeKpiSql").Produces<NativeSqlPreviewView>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/organization/preview", (OrganizationPreviewCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductManagementService service, CancellationToken token) => ProductPriorityEndpoints.WriteAsync(http, antiforgery,
                async login => Results.Ok(await service.PreviewOrganizationAsync(login, request, token))))
            .WithName("PreviewOrganizationRevision").Produces<OrganizationPreviewView>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/organization/confirm", (ManagementConfirmationCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductManagementService service, CancellationToken token) => ProductPriorityEndpoints.WriteAsync(http, antiforgery,
                async login => { await service.ConfirmAsync(login, request, CandidateKind.Organization, token); return Results.NoContent(); }))
            .WithName("ConfirmOrganizationRevision").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/kpi/preview", (ManagedKpiPreviewCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductManagementService service, CancellationToken token) => ProductPriorityEndpoints.WriteAsync(http, antiforgery,
                async login => Results.Ok(await service.PreviewKpiAsync(login, request, token))))
            .WithName("PreviewManagedKpi").Produces<ManagedKpiPreviewView>()
            .Produces(400).Produces(401).Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/kpi/confirm", (ManagementConfirmationCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductManagementService service, CancellationToken token) => ProductPriorityEndpoints.WriteAsync(http, antiforgery,
                async login => { await service.ConfirmAsync(login, request, CandidateKind.KpiDefinition, token); return Results.NoContent(); }))
            .WithName("ConfirmManagedKpi").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/availability/preview", (KpiAvailabilityCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductManagementService service, CancellationToken token) => ProductPriorityEndpoints.WriteAsync(http, antiforgery,
                async login => Results.Ok(await service.PreviewAvailabilityAsync(login, request, token))))
            .WithName("PreviewKpiAvailability").Produces<KpiAvailabilityPreview>().Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
        group.MapPost("/availability/confirm", (ManagementConfirmationCommand request, HttpContext http, IAntiforgery antiforgery,
            ProductManagementService service, CancellationToken token) => ProductPriorityEndpoints.WriteAsync(http, antiforgery,
                async login => { await service.ConfirmAvailabilityAsync(login, request, token); return Results.NoContent(); }))
            .WithName("ConfirmKpiAvailability").Produces(204).Produces(400).Produces(401)
            .Produces(403).Produces<ProductCommandError>(409);
    }

    private static async Task<IResult> ReadAsync(HttpContext http, Func<VerifiedLogin, Task<IResult>> apply)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (ProductLogin.ReadLogin(http.User) is not { } login)
        {
            return Results.StatusCode(403);
        }
        try { return await apply(login); }
        catch (UnauthorizedAccessException) { return Results.StatusCode(403); }
        catch (ArgumentException) { return Results.BadRequest(); }
        catch (InvalidOperationException) { return Results.Conflict(new ProductCommandError("configuration_conflict")); }
        catch (InvalidDataException) { return Results.Conflict(new ProductCommandError("configuration_conflict")); }
    }
}
