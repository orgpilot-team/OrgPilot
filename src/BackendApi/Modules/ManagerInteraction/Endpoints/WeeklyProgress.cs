using System.Globalization;
using Npgsql;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static partial class WeeklyDecisions
{
    private sealed record Progress(string Stage, string Report, DateOnly Day, DateTimeOffset RecordedAt);
    private sealed record TaskInfo(Guid Id, DateOnly Due, DateOnly DecisionDay, DateTimeOffset? StartedAt,
        string Action, string Criterion, string SnapshotId);

    private static async Task<List<Progress>> History(NpgsqlDataSource source, Guid id, string owner,
        DateOnly today, CancellationToken token)
    {
        await using var query = source.CreateCommand("""
            SELECT stage,report,business_day,recorded_at FROM decision_follow_up.weekly_progress
            WHERE assignment_id=@id AND reported_by=@owner AND business_day<=@today
            ORDER BY business_day,recorded_at
            """);
        query.Parameters.AddWithValue("id", id);
        query.Parameters.AddWithValue("owner", owner);
        query.Parameters.AddWithValue("today", today);
        var history = new List<Progress>();
        await using var reader = await query.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
            history.Add(new(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<DateOnly>(2),
                reader.GetFieldValue<DateTimeOffset>(3)));
        return history;
    }

    private static async Task<IResult> ReviewTasks(IServiceProvider services, DecisionActor actor, string executive,
        ProductReplayDay day, ProgressCommand? command, CancellationToken token)
    {
        var source = services.GetRequiredKeyedService<NpgsqlDataSource>("scoped-evidence");
        var snapshot = day.Projection.Snapshot.Id;
        await using var connection = await source.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using var query = new NpgsqlCommand("""
            SELECT assignment_id,proposed_due,decision_day,started_at,approved_action,success_criterion,snapshot_id
            FROM decision_follow_up.weekly_acceptances
            WHERE owner_id=@owner AND manager_id=@executive AND organization_version=@version
              AND replay_id=@replay AND scene=@scene AND decision_day<=@today AND confirmed_at IS NOT NULL
              AND assignment_id IS NOT NULL AND approved_action IS NOT NULL AND success_criterion IS NOT NULL
            ORDER BY registered_at DESC
            """ + (command is null ? "" : " FOR UPDATE"), connection, transaction);
        query.Parameters.AddWithValue("owner", actor.Id);
        query.Parameters.AddWithValue("executive", executive);
        query.Parameters.AddWithValue("version", actor.OrganizationVersion);
        var replay = services.GetRequiredService<ProductReplayContext>();
        query.Parameters.AddWithValue("replay", replay.DecisionReplay);
        query.Parameters.AddWithValue("scene", replay.Scene);
        query.Parameters.AddWithValue("today", day.Run.BusinessDate);
        var rows = new List<TaskInfo>();
        await using (var reader = await query.ExecuteReaderAsync(token))
            while (await reader.ReadAsync(token))
                rows.Add(new(reader.GetGuid(0), reader.GetFieldValue<DateOnly>(1), reader.GetFieldValue<DateOnly>(2),
                    reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3), reader.GetString(4),
                    reader.GetString(5), reader.GetString(6)));
        if (command is not null)
        {
            var task = rows.SingleOrDefault(r => r.Id == command.AssignmentId);
            if (task is null) return Results.NotFound();
            if (!command.Confirmed || command.Stage is not ("reviewing" or "reviewed" or "executed") ||
                string.IsNullOrWhiteSpace(command.Report) || command.Report.Length > 1200) return Results.BadRequest();
            await using var save = new NpgsqlCommand("""
                INSERT INTO decision_follow_up.weekly_progress
                    (assignment_id,stage,reported_by,report,business_day,snapshot_id)
                SELECT @id,@stage,@owner,@report,@today,@snapshot
                WHERE NOT EXISTS (SELECT 1 FROM decision_follow_up.weekly_progress WHERE assignment_id=@id
                    AND (stage='executed' OR stage=@stage OR business_day>@today OR (@stage='reviewing' AND stage='reviewed')))
                ON CONFLICT DO NOTHING
                """, connection, transaction);
            save.Parameters.AddWithValue("id", task.Id);
            save.Parameters.AddWithValue("stage", command.Stage);
            save.Parameters.AddWithValue("owner", actor.Id);
            save.Parameters.AddWithValue("report", command.Report.Trim());
            save.Parameters.AddWithValue("today", day.Run.BusinessDate);
            save.Parameters.AddWithValue("snapshot", snapshot);
            if (await save.ExecuteNonQueryAsync(token) != 1) return Results.Conflict();
            await transaction.CommitAsync(token);
            return Results.Ok(new { assignmentId = task.Id, stage = command.Stage });
        }
        await transaction.CommitAsync(token);
        var dashboard = services.GetRequiredService<ProductDashboardService>();
        var port = services.GetRequiredService<IDashboardEvidencePort>();
        var tasks = new List<object>();
        foreach (var row in rows)
        {
            var from = CalendarWeekSelection.StartOfWeek(row.DecisionDay).AddDays(-7);
            var original = await port.ReadProjectionAsync(row.SnapshotId, token);
            if (original?.Snapshot.OrganizationVersion != actor.OrganizationVersion) continue;
            var evidence = await dashboard.ReadHistoryAsync(actor, original,
                new(actor.ScopeId, ["K_SUP_FRT_MED"], from, from.AddDays(6), null, null, 7), token);
            var progress = await History(source, row.Id, actor.Id, day.Run.BusinessDate, token);
            tasks.Add(new { assignmentId = row.Id, row.Due, row.DecisionDay, row.StartedAt,
                row.Action, row.Criterion, progress,
                evidence = evidence is { Outcome: "available", Truncated: false }
                    ? evidence.Points.OrderBy(p => p.Period).Select(p => new { p.Period, p.Value, p.Unit }) : null });
        }
        return Results.Ok(new { managerId = actor.Id, snapshotId = snapshot, today = day.Run.BusinessDate, tasks });
    }

    private static async Task<object?> Evaluate(IServiceProvider services, DecisionActor actor, ProductReplayDay day,
        WeeklyReview.Metric baseline, List<Progress> progress, CancellationToken token)
    {
        if (progress.SingleOrDefault(p => p.Stage == "executed") is not { } execution) return null;
        var start = CalendarWeekSelection.StartOfWeek(execution.Day).AddDays(7);
        var end = start.AddDays(6);
        var cutoff = day.Run.Cutoff;
        var points = new List<object>();
        var misses = 0;
        var dashboard = services.GetRequiredService<ProductDashboardService>();
        if (cutoff >= start)
        {
            var history = await dashboard.ReadHistoryAsync(actor, day.Projection,
                new(actor.ScopeId, [baseline.Measure], start, cutoff < end ? cutoff : end, null, null, 7), token);
            if (history is { Outcome: "available", Truncated: false } &&
                decimal.TryParse(baseline.Target, NumberStyles.Number, CultureInfo.InvariantCulture, out var threshold))
            {
                foreach (var point in history.Points.OrderBy(x => x.Period))
                {
                    if (point.Period != start.AddDays(points.Count) || point.DefinitionId != baseline.Definition ||
                        point.Unit != baseline.Unit || point.Measure != baseline.Measure || point.ScopeId != actor.ScopeId ||
                        point.DimensionType is not null || !decimal.TryParse(point.Value, NumberStyles.Number,
                            CultureInfo.InvariantCulture, out var value)) break;
                    if (value > threshold) misses++;
                    points.Add(new { date = point.Period, point.Value, met = value <= threshold, point.SourceQueryId });
                }
            }
        }
        var originalMisses = baseline.Days.Count(d => d.Met == false);
        var result = points.Count != 7 ? "pending" : misses < originalMisses ? "improved" :
            misses > originalMisses ? "worse" : "unchanged";
        return new { start, end, cutoff, points, misses, originalMisses, result };
    }
}
