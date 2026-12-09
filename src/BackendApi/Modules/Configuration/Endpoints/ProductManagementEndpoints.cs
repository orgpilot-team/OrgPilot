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
    }
}
