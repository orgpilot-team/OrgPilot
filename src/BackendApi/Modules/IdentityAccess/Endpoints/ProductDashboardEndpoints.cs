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
        group.MapGet("/dates", DatesAsync).WithName("GetDashboardAvailableDates")
            .Produces<DashboardDatesResponse>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/hierarchy", HierarchyAsync).WithName(HierarchyOperation)
            .Produces<DashboardHierarchyResponse>().Produces(401).Produces(403).Produces<DashboardError>(409);
        group.MapGet("/catalog", CatalogAsync).WithName("GetDashboardCatalog")
            .Produces<DashboardCatalogResponse>().Produces(401).Produces(403).Produces<DashboardError>(409);
        group.MapGet("/scope", ScopeAsync).WithName("GetDashboardScope")
            .Produces<DashboardScopeResponse>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/workload", WorkloadAsync).WithName("GetDashboardWorkload")
            .Produces<DashboardWorkloadResponse>().Produces(401).Produces(403).Produces<DashboardError>(409);
        group.MapGet("/history", HistoryAsync).WithName(HistoryOperation)
            .Produces<DashboardHistoryResponse>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/comparison", ComparisonAsync).WithName(ComparisonOperation)
            .Produces<DashboardPeriodComparison>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/sales-target", SalesTargetAsync).WithName(SalesTargetOperation)
            .Produces<DashboardSalesTarget>().Produces(401).Produces(403).Produces<DashboardError>(409);
        group.MapGet("/additional-kpis", AdditionalAsync).WithName("GetDashboardAdditionalKpis")
            .Produces<AdditionalKpiPage>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/workflows", WorkflowsAsync).WithName(WorkflowOperation)
            .Produces<WorkflowStateResponse>().Produces(401).Produces(403).Produces<DashboardError>(409);
    }

    internal static void MapProductHome(this RouteGroupBuilder accounts)
    {
        var group = accounts.MapGroup("/home")
            .RequireAuthorization(policy => policy.AddAuthenticationSchemes(ProductLogin.SessionScheme)
                .RequireAuthenticatedUser());
        group.MapGet("/health-review", async (string? expectedSnapshotId, DateOnly? dataThrough,
            string? expectedHistoricalSnapshotId, HttpContext http, DecisionFollowUpService actors,
            IDashboardEvidencePort query, ProductDashboardService dashboard, CancellationToken token) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough,
                expectedHistoricalSnapshotId, http, actors, query, token, requireHistoricalPins: true);
            if (error is not null) return error;
            var review = await dashboard.ReadHomeReviewAsync(actor!, projection!, token);
            return review is null ? Results.StatusCode(403) : Results.Ok(review);
        }).ExcludeFromDescription();
        group.MapGet("/health", HomeHealthAsync).WithName("GetHomeHealth")
            .Produces<HomeHealthResponse>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
        group.MapGet("/signals", HomeSignalsAsync).WithName("GetHomeSignals")
            .Produces<HomeSignalsResponse>().Produces<DashboardError>(400).Produces(401).Produces(403)
            .Produces<DashboardError>(409);
    }

    private static async Task<IResult> HomeSignalsAsync(string? expectedSnapshotId, DateOnly? dataThrough,
        string? expectedHistoricalSnapshotId, int? limit, HttpContext http, DecisionFollowUpService actors,
        IDashboardEvidencePort query, ProductDashboardService dashboard, CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough,
            expectedHistoricalSnapshotId, http, actors, query, token, requireHistoricalPins: true);
        if (error is not null)
        {
            return error;
        }
        if (limit is < 1 or > 100)
        {
            return Results.BadRequest(new DashboardError("invalid_home_signal_limit"));
        }
        var response = await dashboard.ReadHomeSignalsAsync(actor!, projection!, limit ?? 50, token);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> HomeHealthAsync(string? expectedSnapshotId, DateOnly? dataThrough,
        string? expectedHistoricalSnapshotId, HttpContext http, DecisionFollowUpService actors,
        IDashboardEvidencePort query, ProductDashboardService dashboard, CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough,
            expectedHistoricalSnapshotId, http, actors, query, token, requireHistoricalPins: true);
        if (error is not null)
        {
            return error;
        }
        var response = await dashboard.ReadHomeHealthAsync(actor!, projection!, token);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> DatesAsync(DateOnly from, DateOnly through, string? expectedSnapshotId,
        HttpContext http, DecisionFollowUpService actors, IDashboardEvidencePort query,
        ProductDashboardService dashboard, CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, null, null, http, actors, query, token);
        if (error is not null)
        {
            return error;
        }
        try
        {
            var response = await dashboard.ReadDatesAsync(actor!, projection!, from, through, token);
            return response is null ? Results.StatusCode(403) : Results.Ok(response);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest(new DashboardError("invalid_date_window"));
        }
    }

    private static async Task<IResult> HierarchyAsync(string? expectedSnapshotId, DateOnly? dataThrough, string? expectedHistoricalSnapshotId, HttpContext http,
        DecisionFollowUpService actors, IDashboardEvidencePort query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null)
        {
            return error;
        }
        var response = dashboard.ReadHierarchy(actor!, projection!);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> CatalogAsync(string scopeId, string? expectedSnapshotId, DateOnly? dataThrough,
        string? expectedHistoricalSnapshotId, HttpContext http, DecisionFollowUpService actors,
        IDashboardEvidencePort query, ProductDashboardService dashboard, CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        var response = await dashboard.ReadCatalogAsync(actor!, projection!, scopeId, token);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> ScopeAsync(string scopeId, string? after, string? expectedSnapshotId,
        DateOnly? dataThrough, string? expectedHistoricalSnapshotId, HttpContext http, DecisionFollowUpService actors,
        IDashboardEvidencePort query, ProductDashboardService dashboard, CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        if (after is not null && (expectedSnapshotId is null || dataThrough is not null && expectedHistoricalSnapshotId is null))
            return Results.BadRequest(new DashboardError("scope_cursor_requires_snapshot"));
        try
        {
            var response = await dashboard.ReadScopeAsync(actor!, projection!, scopeId, after, token);
            return response is null ? Results.StatusCode(403) : Results.Ok(response);
        }
        catch (ArgumentException) { return Results.BadRequest(new DashboardError("invalid_scope_cursor")); }
    }

    private static async Task<IResult> WorkloadAsync(string scopeId, string? expectedSnapshotId, DateOnly? dataThrough,
        string? expectedHistoricalSnapshotId, HttpContext http, DecisionFollowUpService actors,
        IDashboardEvidencePort query, ProductDashboardService dashboard, CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null) return error;
        var response = await dashboard.ReadWorkloadAsync(actor!, projection!, scopeId, token);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> HistoryAsync(string scopeId, string measure, DateOnly from, DateOnly through,
        string? dimensionType, string? dimensionValue, int? limit, DateOnly? beforePeriod, string? afterDimensionValue,
        string? expectedSnapshotId, DateOnly? dataThrough, string? expectedHistoricalSnapshotId, bool? includeChart,
        bool? chartComparison,
        HttpContext http, DecisionFollowUpService actors, IDashboardEvidencePort query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null)
        {
            return error;
        }
        try
        {
            // A subsequent page must retain its exact current and historical fences.
            if (beforePeriod is not null && (expectedSnapshotId is null ||
                dataThrough is not null && expectedHistoricalSnapshotId is null))
            {
                return Results.BadRequest(new DashboardError("history_cursor_requires_snapshot"));
            }
            if (!HasHistoryChartSnapshotPins(includeChart, expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId))
            {
                return Results.BadRequest(new DashboardError("history_chart_requires_snapshot"));
            }
            if (chartComparison == true && includeChart != true)
            {
                return Results.BadRequest(new DashboardError("comparison_requires_history_chart"));
            }
            var selection = new RegisteredMetricSelection(scopeId, [measure], from, through,
                dimensionType, dimensionValue, limit ?? 30)
            {
                DashboardRead = true, BeforePeriod = beforePeriod, AfterDimensionValue = afterDimensionValue
            };
            var response = await dashboard.ReadHistoryAsync(actor!, projection!, selection, token,
                includeChart == true, chartComparison == true);
            return response is null ? Results.StatusCode(403) : Results.Ok(response);
        }
        catch (ArgumentException)
        {
            return Results.BadRequest(new DashboardError("invalid_history_selection"));
        }
    }

    internal static bool HasHistoryChartSnapshotPins(bool? includeChart, string? expectedSnapshotId,
        DateOnly? dataThrough, string? expectedHistoricalSnapshotId) =>
        includeChart != true || !string.IsNullOrWhiteSpace(expectedSnapshotId) &&
        (dataThrough is null || !string.IsNullOrWhiteSpace(expectedHistoricalSnapshotId));

    private static async Task<IResult> ComparisonAsync(string scopeId, string measure, DateOnly from, DateOnly through,
        string? dimensionType, string? dimensionValue, string? expectedSnapshotId, DateOnly? dataThrough, string? expectedHistoricalSnapshotId, HttpContext http,
        DecisionFollowUpService actors, IDashboardEvidencePort query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null)
        {
            return error;
        }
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

    private static async Task<IResult> SalesTargetAsync(string scopeId, string? expectedSnapshotId, DateOnly? dataThrough, string? expectedHistoricalSnapshotId, HttpContext http,
        DecisionFollowUpService actors, IDashboardEvidencePort query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null)
        {
            return error;
        }
        var response = await dashboard.ReadSalesTargetAsync(actor!, projection!, scopeId, token);
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<IResult> AdditionalAsync(string scopeId, DateOnly from, DateOnly through,
        string? after, int? limit, string? expectedSnapshotId, DateOnly? dataThrough, string? expectedHistoricalSnapshotId,
        HttpContext http, DecisionFollowUpService actors, IDashboardEvidencePort query, ProductAdditionalKpiService service,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId, http, actors, query, token);
        if (error is not null)
        {
            return error;
        }
        if (after is not null && (expectedSnapshotId is null || dataThrough is not null && expectedHistoricalSnapshotId is null))
        {
            return Results.BadRequest(new DashboardError("additional_cursor_requires_snapshot"));
        }
        try
        {
            var result = await service.ReadAsync(actor!, projection!, scopeId, from, through, after, limit, dataThrough is null, token);
            return result is null?Results.StatusCode(403):Results.Ok(result);
        }
        catch (ArgumentException){return Results.BadRequest(new DashboardError("invalid_additional_kpi_selection"));}
        catch (InvalidDataException){return Results.Conflict(new DashboardError("additional_kpi_evidence_changed"));}
    }

    private static async Task<IResult> WorkflowsAsync(string scopeId, string? expectedSnapshotId, DateOnly? dataThrough, string? expectedHistoricalSnapshotId, HttpContext http,
        DecisionFollowUpService actors, IDashboardEvidencePort query, ProductDashboardService dashboard,
        CancellationToken token)
    {
        var (actor, projection, error) = await ResolveAsync(expectedSnapshotId, dataThrough, expectedHistoricalSnapshotId,
            http, actors, query, token, allowWorkflowRevision: true);
        if (error is not null)
        {
            return error;
        }
        var response = await dashboard.ReadWorkflowsAsync(actor!, projection!, scopeId, token,
            expectedSnapshotId ?? (dataThrough is null ? projection!.Snapshot.Id : null));
        return response is null ? Results.StatusCode(403) : Results.Ok(response);
    }

    private static async Task<(DecisionActor? Actor, EvidenceProjection? Projection, IResult? Error)> ResolveAsync(
        string? expectedSnapshotId, DateOnly? dataThrough, string? expectedHistoricalSnapshotId, HttpContext http, DecisionFollowUpService actors, IDashboardEvidencePort query,
        CancellationToken token, bool allowWorkflowRevision = false, bool requireHistoricalPins = false)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (await actors.ResolveActorAsync(ProductLogin.ReadLogin(http.User), token) is not { } actor)
        {
            return (null, null, Results.StatusCode(403));
        }
        if (requireHistoricalPins && (dataThrough is not null || expectedHistoricalSnapshotId is not null) &&
            (dataThrough is null || string.IsNullOrWhiteSpace(expectedSnapshotId) ||
             string.IsNullOrWhiteSpace(expectedHistoricalSnapshotId)))
        {
            return (null, null, Results.BadRequest(new DashboardError("historical_read_requires_snapshot_pins")));
        }
        var projection = await query.ReadLatestProjectionAsync(token);
        if (projection is null || projection.Snapshot.OrganizationVersion != actor.OrganizationVersion ||
            expectedSnapshotId is not null && projection.Snapshot.Id != expectedSnapshotId)
        {
            return (null, null, Results.Conflict(new DashboardError("projection_changed")));
        }

        if (dataThrough is { } date)
        {
            var currentCutoff = await query.ReadCutoffAsync(projection.Snapshot.Id, token);
            if (currentCutoff is null || date > currentCutoff.Value)
                return (null, null, Results.Conflict(new DashboardError("historical_projection_unavailable")));
            EvidenceProjection? historical;
            if (allowWorkflowRevision && expectedHistoricalSnapshotId is not null)
            {
                // A supplied revision must belong to the independently validated chain for this date.
                // The service still applies both current and pinned organization authority.
                var revisions = await query.ReadWorkflowDatesAsync(date, date, token);
                historical = revisions.Any(row => row.SnapshotId == expectedHistoricalSnapshotId)
                    ? await query.ReadProjectionAsync(expectedHistoricalSnapshotId, token) : null;
            }
            else
            {
                historical = await query.ReadProjectionAtCutoffAsync(date, token);
            }
            if (historical is null)
                return (null, null, Results.Conflict(new DashboardError("historical_projection_unavailable")));
            projection = historical;
        }
        if (expectedHistoricalSnapshotId is not null && projection.Snapshot.Id != expectedHistoricalSnapshotId)
        {
            return (null, null, Results.Conflict(new DashboardError("projection_changed")));
        }
        return (actor, projection, null);
    }

    internal sealed record DashboardError(string Code);
}
