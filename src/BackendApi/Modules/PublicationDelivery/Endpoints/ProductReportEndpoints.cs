using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal static class ProductReportEndpoints
{
    internal const string ListOperation = "GetReportVersions";
    internal const string VersionOperation = "GetReportVersion";

    internal static void MapProductReports(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/reports")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapGet("/", ListAsync).WithName(ListOperation).Produces<ReportVersionPage>()
            .Produces<ProductReportError>(400).Produces(401).Produces(403).Produces<ProductReportError>(409);
        group.MapGet("/version", VersionAsync).WithName(VersionOperation).Produces<ReportVersionView>()
            .Produces(401).Produces(403).Produces(404).Produces<ProductReportError>(409);
    }

    private static async Task<IResult> ListAsync(int? limit, string? beforeVersionRef, string? expectedSnapshotId,
        HttpContext http, DecisionFollowUpService actors, IPublishedReportReadPort query,
        ReportPresentationService reports, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
        {
            return Results.StatusCode(403);
        }
        var current = await query.ReadLatestProjectionAsync(token);
        if (current is null || current.Snapshot.OrganizationVersion != actor.OrganizationVersion ||
            expectedSnapshotId is not null && current.Snapshot.Id != expectedSnapshotId)
        {
            return Results.Conflict(new ProductReportError("projection_changed"));
        }
        try
        {
            var page = await reports.ReadVersionsAsync(actor, current, limit, beforeVersionRef, token);
            return page is null ? Results.StatusCode(403) : Results.Ok(page);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest(new ProductReportError("invalid_report_page"));
        }
    }

    private static async Task<IResult> VersionAsync(string versionRef, string? expectedSnapshotId,
        HttpContext http, DecisionFollowUpService actors, IPublishedReportReadPort query,
        ReportPresentationService reports, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
        {
            return Results.StatusCode(403);
        }
        var current = await query.ReadLatestProjectionAsync(token);
        if (current is null || current.Snapshot.OrganizationVersion != actor.OrganizationVersion ||
            expectedSnapshotId is not null && current.Snapshot.Id != expectedSnapshotId)
        {
            return Results.Conflict(new ProductReportError("projection_changed"));
        }
        var result = await reports.ReadVersionAsync(actor, current, versionRef, token);
        return result is null ? Results.NotFound() : Results.Ok(result);
    }

    internal sealed record ProductReportError(string Code);
}
