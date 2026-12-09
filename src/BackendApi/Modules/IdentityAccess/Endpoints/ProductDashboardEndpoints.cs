using OrgPilot.BackendApi.Modules.ManagerInteraction;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal static class ProductDashboardEndpoints
{
    internal const string HierarchyOperation = "GetDashboardHierarchy";
    internal const string HistoryOperation = "GetDashboardMetricHistory";
    internal const string WorkflowOperation = "GetWorkflowState";
    internal const string ComparisonOperation = "GetDashboardPeriodComparison";
    internal const string SalesTargetOperation = "GetDashboardSalesTarget";

    internal static void MapProductDashboard(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/dashboard")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapGet("/hierarchy", HierarchyAsync).WithName(HierarchyOperation)
            .Produces<DashboardHierarchyResponse>().Produces(401).Produces(403).Produces<DashboardError>(409);
        group.MapGet("/history", HistoryAsync).WithName(HistoryOperation)
            .Produces<DashboardHistoryResponse>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/comparison", ComparisonAsync).WithName(ComparisonOperation)
            .Produces<DashboardPeriodComparison>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/sales-target", SalesTargetAsync).WithName(SalesTargetOperation)
            .Produces<DashboardSalesTarget>().Produces(401).Produces(403).Produces<DashboardError>(409);
        group.MapGet("/workflows", WorkflowsAsync).WithName(WorkflowOperation)
            .Produces<WorkflowStateResponse>().Produces(401).Produces(403).Produces<DashboardError>(409);
    }

    private static async Task<IResult> HierarchyAsync(string? expectedSnapshotId, HttpContext http,
        DecisionFollowUpService actors, PostgreSqlScopedQuery query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        var response = dashboard.ReadHierarchy(actor!, projection!);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> HistoryAsync(string scopeId, string measure, DateOnly from, DateOnly through,
        string? dimensionType, string? dimensionValue, int? limit, string? expectedSnapshotId, HttpContext http,
        DecisionFollowUpService actors, PostgreSqlScopedQuery query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        try
        {
            var selection = new RegisteredMetricSelection(scopeId, [measure], from, through,
                dimensionType, dimensionValue, limit ?? RegisteredMetricSelection.DashboardMaximumRecords);
            var response = await dashboard.ReadHistoryAsync(actor!, projection!, selection, token);
            return response is null ? Results.StatusCode(403) : Results.Ok(response);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest(new DashboardError("invalid_history_selection"));
        }
    }

    private static async Task<IResult> ComparisonAsync(string scopeId, string measure, DateOnly from, DateOnly through,
        string? dimensionType, string? dimensionValue, string? expectedSnapshotId, HttpContext http,
        DecisionFollowUpService actors, PostgreSqlScopedQuery query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        try
        {
            var selection = new RegisteredMetricSelection(scopeId, [measure], from, through,
                dimensionType, dimensionValue, RegisteredMetricSelection.DashboardMaximumRecords);
            var response = await dashboard.ReadComparisonAsync(actor!, projection!, selection, token);
            return response is null ? Results.StatusCode(403) : Results.Ok(response);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest(new DashboardError("invalid_comparison_selection"));
        }
    }

    private static async Task<IResult> SalesTargetAsync(string scopeId, string? expectedSnapshotId, HttpContext http,
        DecisionFollowUpService actors, PostgreSqlScopedQuery query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        var response = await dashboard.ReadSalesTargetAsync(actor!, projection!, scopeId, token);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> WorkflowsAsync(string scopeId, string? expectedSnapshotId, HttpContext http,
        DecisionFollowUpService actors, PostgreSqlScopedQuery query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        var response = await dashboard.ReadWorkflowsAsync(actor!, projection!, scopeId, token);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<(DecisionActor? Actor, EvidenceProjection? Projection, IResult? Error)> ResolveAsync(
        string? expectedSnapshotId, HttpContext http, DecisionFollowUpService actors, PostgreSqlScopedQuery query,
        CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
            return (null, null, Results.StatusCode(403));
        var projection = await query.ReadLatestProjectionAsync(token);
        return projection is null || projection.Snapshot.OrganizationVersion != actor.OrganizationVersion ||
            expectedSnapshotId is not null && projection.Snapshot.Id != expectedSnapshotId
            ? (null, null, Results.Conflict(new DashboardError("projection_changed")))
            : (actor, projection, null);
    }

    internal sealed record DashboardError(string Code);
}
