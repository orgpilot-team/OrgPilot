using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static class Day62TestBridge
{
    internal static void Map(WebApplication app)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted" ||
            Environment.GetEnvironmentVariable("DAY62_TEST_BRIDGE") != "1")
            throw new InvalidOperationException("Disposable test runner required.");
        app.MapPost("/_day62/submit", async (ManagerQuestionRequest request, ProductReplayContext replay,
            InteractiveQuestionService questions, CancellationToken ct) =>
        {
            var selected = await replay.ReadAsync(ct) ?? throw new InvalidOperationException("Replay pin unavailable");
            if (selected.Run.DropDay != 61 || selected.Run.BusinessDate != new DateOnly(2026,9,22))
                throw new InvalidOperationException("Unexpected replay day");
            var snapshot = selected.Projection.Snapshot;
            var actor = new DecisionActor("M01", "ORG", selected.Projection.Organization,
                snapshot.OrganizationVersion, selected.Run.Configuration.BusinessDay, selected.Run.BusinessDate, selected.Now);
            var job = await questions.SubmitAsync(actor, request with { ExpectedSnapshotId = snapshot.Id }, ct);
            return Results.Json(new { jobId = job, snapshotId = snapshot.Id });
        }).AllowAnonymous();
        app.MapGet("/_day62/status/{jobId}", async (string jobId, ProductReplayContext replay,
            InteractiveQuestionService questions, CancellationToken ct) =>
        {
            var selected = await replay.ReadAsync(ct) ?? throw new InvalidOperationException("Replay pin unavailable");
            var actor = new DecisionActor("M01", "ORG", selected.Projection.Organization,
                selected.Projection.Snapshot.OrganizationVersion, selected.Run.Configuration.BusinessDay,
                selected.Run.BusinessDate, selected.Now);
            var status = await questions.ReadStatusAsync(actor, jobId, ct);
            return status is null ? Results.NotFound() : Results.Json(status);
        }).AllowAnonymous();
    }
}
