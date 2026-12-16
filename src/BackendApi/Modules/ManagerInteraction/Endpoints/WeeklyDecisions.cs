using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

// Replay decisions have no connection to live task dispatch or operational effect runs.
internal static partial class WeeklyDecisions
{
    internal sealed record Command(string JobId, string ConversationId, string SnapshotId, string? Acceptance, bool Confirmed = false, bool AssignSupport = false, string? PreviewScene = null);
    internal sealed record ProgressCommand(Guid AssignmentId, string SnapshotId, string Stage, string Report, bool Confirmed);
    private sealed record Entry(string JobId, string ConversationId, string Acceptance, string OwnerId,
        DateOnly DecisionDay, DateOnly ProposedDue, DateTimeOffset? RegisteredAt, DateTimeOffset? ReviewedAt, DateTimeOffset? ConfirmedAt, Guid? AssignmentId = null, DateTimeOffset? StartedAt = null);

    internal static void Map(RouteGroupBuilder group)
    {
        var routes = group.MapGroup("/weekly-decisions").ExcludeFromDescription();
        routes.MapGet("/assigned", (HttpContext http, CancellationToken token) => Assigned(http, null, token));
        routes.MapPost("/assigned/progress", (ProgressCommand command, HttpContext http, CancellationToken token) => Assigned(http, command, token));
        routes.MapGet("/", (HttpContext http, CancellationToken token) => Handle(http, null, false, token));
        routes.MapPost("/", (Command command, HttpContext http, CancellationToken token) => Handle(http, command, false, token));
        routes.MapPost("/preview", (Command command, HttpContext http, CancellationToken token) => Handle(http, command, true, token));
    }

    private static bool CanDelegate(DecisionActor actor, string executive, string support) =>
        DecisionFollowUpPolicy.HasAssignment(actor.Organization, executive, "ORG") &&
        DecisionFollowUpPolicy.HasAssignment(actor.Organization, support, "U_SUP") &&
        DecisionFollowUpPolicy.Covers(actor.Organization, "ORG", "U_SUP");

    private static async Task<IResult> Assigned(HttpContext http, ProgressCommand? command, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        var services = http.RequestServices;
        if (command is not null && !await services.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
            return Results.StatusCode(403);
        if (!services.GetRequiredService<IConfiguration>().GetValue<bool>("ProductApi:WeeklyReview") ||
            services.GetService<ProductReplayContext>() is not { } replay ||
            await replay.ReadAsync(token) is not { } day ||
            await services.GetRequiredService<DecisionFollowUpService>().ResolveActorAsync(
                ProductLogin.ReadLogin(http.User), token) is not { ScopeId: "U_SUP" } actor ||
            actor.OrganizationVersion != day.Projection.Snapshot.OrganizationVersion ||
            actor.Organization.Managers.SingleOrDefault(x => x.ScopeId == "ORG") is not { } executive ||
            !CanDelegate(actor, executive.Id, actor.Id)) return Results.NotFound();

        var snapshot = day.Projection.Snapshot.Id;
        if (command is not null && command.SnapshotId != snapshot) return Results.NotFound();
        return await ReviewTasks(services, actor, executive.Id, day, command, token);
    }

    private static async Task<IResult> Handle(HttpContext http, Command? command, bool preview, CancellationToken token)
    {
        http.Response.Headers.CacheControl = "no-store";
        var services = http.RequestServices;
        if (command is not null && !await services.GetRequiredService<IAntiforgery>().IsRequestValidAsync(http))
            return Results.StatusCode(403);
        if (!services.GetRequiredService<IConfiguration>().GetValue<bool>("ProductApi:WeeklyReview") ||
            services.GetService<ProductReplayContext>() is not { } replay ||
            await replay.ReadAsync(token) is not { } day ||
            await services.GetRequiredService<DecisionFollowUpService>().ResolveActorAsync(
                ProductLogin.ReadLogin(http.User), token) is not { ScopeId: "ORG" } actor ||
            actor.OrganizationVersion != day.Projection.Snapshot.OrganizationVersion ||
            actor.Organization.Managers.SingleOrDefault(x => x.ScopeId == "U_SUP") is not { } owner ||
            !CanDelegate(actor, actor.Id, owner.Id))
            return Results.NotFound();

        var snapshot = day.Projection.Snapshot.Id;
        var questions = services.GetRequiredService<InteractiveQuestionService>();
        var source = services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence");
        async Task<(string[] Lines, WeeklyReview.Metric Metric)?> Recommendation(string id)
        {
            if (await questions.ReadStatusAsync(actor, id, token) is not { State: "succeeded", Answer: { } answer } ||
                WeeklyReview.Evidence(answer) is not { Tool: "recommend", Focus: "K_ORG_FRT_MED" } evidence ||
                evidence.Metrics.FirstOrDefault(m => m.Measure == evidence.Focus && m.Scope == "ORG")
                    is not { Days.Length: 7, Target: not null, Direction: -1 } metric ||
                !metric.Days.Any(d => d.Met == false)) return null;
            var lines = answer.GetProperty("answer_fa").GetString()?.Split('\n');
            return lines is { Length: 5 } ? (lines, metric) : null;
        }

        NpgsqlCommand Scoped(string sql)
        {
            var query = source.CreateCommand(sql);
            query.Parameters.AddWithValue("manager", actor.Id);
            query.Parameters.AddWithValue("version", actor.OrganizationVersion);
            query.Parameters.AddWithValue("snapshot", snapshot);
            query.Parameters.AddWithValue("replay", replay.DecisionReplay);
            query.Parameters.AddWithValue("scene", replay.Scene);
            query.Parameters.AddWithValue("asof", day.Run.BusinessDate);
            return query;
        }

        const string filter = "manager_id=@manager AND organization_version=@version AND snapshot_id=@snapshot";
        if (command is not null)
        {
            if (command.SnapshotId != snapshot || string.IsNullOrWhiteSpace(command.ConversationId) ||
                await Recommendation(command.JobId) is not { } proposal) return Results.NotFound();
            if (!preview && command.PreviewScene != replay.Scene) return Results.Conflict();
            if (preview == command.Confirmed || command.AssignSupport != command.Confirmed) return Results.BadRequest();
            {
                // The text records the request. Only the explicit confirmation authorizes assignment.
                if (string.IsNullOrWhiteSpace(command.Acceptance) || command.Acceptance.Length > 4000)
                    return Results.BadRequest();
                await using var existing = Scoped($"""
                    SELECT 1 FROM decision_follow_up.weekly_acceptances
                    WHERE {filter} AND scene=@scene AND job_id=@job AND conversation_id=@conversation
                    """);
                existing.Parameters.AddWithValue("job", command.JobId);
                existing.Parameters.AddWithValue("conversation", command.ConversationId);
                if (await existing.ExecuteScalarAsync(token) is null)
                {
                    QuestionHistoryPage? history = null;
                    QuestionHistoryItem? latest;
                    do
                    {
                        history = await questions.ReadHistoryAsync(actor, history?.NextBeforeCreatedAt,
                            history?.NextBeforeJobId, 50, token);
                        latest = history.Items.FirstOrDefault(i => i.ConversationId == command.ConversationId);
                    } while (latest is null && history.NextBeforeJobId is not null);
                    if (latest is null || latest.JobId != command.JobId || latest.ScopeId != actor.ScopeId ||
                        latest.SnapshotId != snapshot) return Results.Conflict();
                }
            }
            if (preview)
            {
                var draft = new Entry(command.JobId, command.ConversationId, command.Acceptance!, owner.Id,
                    actor.Today, actor.Today.AddDays(3), null, null, null);
                return Results.Ok(new { managerId = actor.Id, snapshotId = snapshot,
                    decisions = new[] { new { previewScene = replay.Scene, entry = draft, action = proposal.Lines[2], criterion = proposal.Lines[3],
                        risk = proposal.Lines[4], metric = proposal.Metric } } });
            }
            await using var mutation = Scoped("""
                INSERT INTO decision_follow_up.weekly_acceptances
                    (job_id,manager_id,organization_version,snapshot_id,conversation_id,acceptance,owner_id,decision_day,proposed_due,confirmed_at,assignment_id,replay_id,approved_action,success_criterion,scene)
                VALUES (@job,@manager,@version,@snapshot,@conversation,@text,@owner,@today,@due,clock_timestamp(),gen_random_uuid(),@replay,@action,@criterion,@scene)
                ON CONFLICT (job_id) DO NOTHING
                """);
            mutation.Parameters.AddWithValue("job", command.JobId);
            mutation.Parameters.AddWithValue("action", proposal.Lines[2]);
            mutation.Parameters.AddWithValue("criterion", proposal.Lines[3]);
            mutation.Parameters.AddWithValue("conversation", command.ConversationId);
            {
                mutation.Parameters.AddWithValue("text", command.Acceptance!);
                mutation.Parameters.AddWithValue("owner", owner.Id);
                mutation.Parameters.AddWithValue("today", actor.Today);
                mutation.Parameters.AddWithValue("due", actor.Today.AddDays(3));
            }
            if (await mutation.ExecuteNonQueryAsync(token) == 0)
            {
                await using var verify = Scoped($"""
                    SELECT 1 FROM decision_follow_up.weekly_acceptances WHERE {filter}
                    AND scene=@scene AND job_id=@job AND conversation_id=@conversation AND replay_id=@replay
                    """);
                verify.Parameters.AddWithValue("job", command.JobId);
                verify.Parameters.AddWithValue("conversation", command.ConversationId);
                if (await verify.ExecuteScalarAsync(token) is null) return Results.Conflict();
            }
        }

        var rows = new List<Entry>();
        await using var select = Scoped($"""
            SELECT job_id,conversation_id,acceptance,owner_id,decision_day,proposed_due,registered_at,reviewed_at,confirmed_at,assignment_id,started_at
            FROM decision_follow_up.weekly_acceptances
            WHERE manager_id=@manager AND organization_version=@version AND owner_id=@support AND scene=@scene
              AND ((replay_id=@replay AND decision_day<=@asof) OR (replay_id IS NULL AND snapshot_id=@snapshot))
            ORDER BY registered_at DESC LIMIT 50
            """);
        select.Parameters.AddWithValue("support", owner.Id);
        await using (var reader = await select.ExecuteReaderAsync(token))
        {
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetFieldValue<DateOnly>(4), reader.GetFieldValue<DateOnly>(5),
                    reader.GetFieldValue<DateTimeOffset>(6), reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
                    reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
                    reader.IsDBNull(9) ? null : reader.GetGuid(9),
                    reader.IsDBNull(10) ? null : reader.GetFieldValue<DateTimeOffset>(10)));
        }
        var result = new List<object>();
        foreach (var row in rows)
        {
            if (await Recommendation(row.JobId) is not { } accepted) continue;
            var progress = row.AssignmentId is { } assignment
                ? await History(source, assignment, row.OwnerId, day.Run.BusinessDate, token) : [];
            var outcome = await Evaluate(services, actor, day, accepted.Metric, progress, token);
            result.Add(new { entry = row, progress, outcome, action = accepted.Lines[2], criterion = accepted.Lines[3],
                risk = accepted.Lines[4], metric = accepted.Metric });
        }
        return Results.Ok(new { managerId = actor.Id, snapshotId = snapshot, decisions = result });
    }
}
