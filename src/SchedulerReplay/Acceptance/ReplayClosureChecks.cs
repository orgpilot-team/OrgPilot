using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.RunControl;

namespace OrgPilot.Acceptance;

// The real predecessor reader and durable manager-input receipts must distinguish
// lost formal artifacts from missing deterministic state. All rows are test fixtures.
internal static class ReplayClosureChecks
{
    internal static async Task RunAsync(NpgsqlDataSource api, NpgsqlDataSource fixture,
        ConfigurationDbContext configuration, string prefix, Action<bool, string> check)
    {
        var store = new ReplayRunStore(configuration);
        var receipts = new ReplayInteractionStore(api);
        var day = new DateOnly(2026, 11, 30);
        var question = new ScriptedInput("question", 0, day, "M1", "question", 0, "پرسش آزمایشی");
        var upload = new ScriptedInput("upload", 0, day, "M1", "upload", 1, "سند آزمایشی");
        var decision = new ScriptedInput("decision", 0, day, "M1", "decision", 2, "تصمیم آزمایشی");
        var replay = prefix + "-closure";
        var run = await SeedAsync(replay, 0, true, [question, upload, decision]);

        await configuration.Database.OpenConnectionAsync();
        try
        {
            check(await BlockedAsync(replay, 1), "A replay cannot advance past missing required manager input receipts");
            var queued = await receipts.RecordAsync(run, question, new("queued", "fixture-question-job", null), default);
            check(queued.State == "queued" && await BlockedAsync(replay, 1),
                "A queued question is not a terminal manager input");
            var accepted = await receipts.RecordAsync(run, question,
                new("artifact_failed", queued.JobId, "qa-export-deadline"), default);
            await receipts.RecordAsync(run, upload, new("applied", "fixture-document-job", null), default);
            check(await BlockedAsync(replay, 1),
                "A missing decision still blocks the next day after an artifact-only QA failure");
            await receipts.RecordAsync(run, decision, new("applied", null, null), default);
            var history = await store.ReadHistoryAsync(replay, 1, default);
            check(history.BatchIds.SequenceEqual([run + "-batch"]) && history.AnalyticsId == run + "-analytics",
                "A validated QA with failed export allows continuation when deterministic state and other inputs are complete");
            check(await receipts.RecordAsync(run, question, new("exported", queued.JobId, null), default) == accepted &&
                await receipts.ReadAsync(run, question.Id, default) == accepted,
                "Terminal artifact failure stays visible and cannot be silently converted into successful coverage");

            await SeedAsync(replay, 1, false, []);
            check(await BlockedAsync(replay, 2),
                "A hard deterministic predecessor failure blocks the following day despite earlier valid state");

            var other = prefix + "-failed-upload";
            var otherRun = await SeedAsync(other, 0, true, [upload]);
            await receipts.RecordAsync(otherRun, upload, new("failed", null, "interaction-not-accepted"), default);
            check(await BlockedAsync(other, 1), "A failed document interaction is a hard predecessor failure");

            var skipped = prefix + "-gap";
            await SeedAsync(skipped, 1, true, []);
            check(await BlockedAsync(skipped, 2), "A missing replay day cannot be skipped");
        }
        finally
        {
            await configuration.Database.CloseConnectionAsync();
        }

        async Task<bool> BlockedAsync(string replayId, int nextDay)
        {
            try
            {
                await store.ReadHistoryAsync(replayId, nextDay, default);
                return false;
            }
            catch (ReplayPredecessorException)
            {
                return true;
            }
        }

        async Task<string> SeedAsync(string replayId, int dropDay, bool succeeded,
            IReadOnlyList<ScriptedInput> inputs)
        {
            var id = replayId + "-" + dropDay;
            await using var command = fixture.CreateCommand("""
                INSERT INTO run_control.runs(id,replay_id,drop_day,plan,due_at,state,trace_parent)
                VALUES(@run,@replay,@day,@plan,clock_timestamp()+interval '1 minute','queued','fixture');
                INSERT INTO run_control.jobs(run_id,stage,sequence,state,result,failure)
                VALUES(@run,'intake',0,'succeeded',@batch,NULL),
                      (@run,'snapshot',1,'succeeded',@snapshot,NULL),
                      (@run,'kpis',2,@state,@kpis,@failure),
                      (@run,'report-evidence',3,@evidence_state,@analytics,@failure);
                """);
            command.Parameters.AddWithValue("run", id);
            command.Parameters.AddWithValue("replay", replayId);
            command.Parameters.AddWithValue("day", dropDay);
            command.Parameters.AddWithValue("plan", NpgsqlDbType.Jsonb,
                JsonSerializer.Serialize(new { RequiresManagerInteractions = true,
                    Inputs = inputs.Select(input => new { input.Id, input.Kind }).ToArray() }));
            command.Parameters.AddWithValue("batch", id + "-batch");
            command.Parameters.AddWithValue("snapshot", id + "-snapshot");
            command.Parameters.AddWithValue("state", succeeded ? "succeeded" : "failed");
            command.Parameters.AddWithValue("evidence_state", succeeded ? "succeeded" : "blocked");
            command.Parameters.AddWithValue("kpis", NpgsqlDbType.Text, succeeded ? (object)(id + "-kpis") : DBNull.Value);
            command.Parameters.AddWithValue("analytics", NpgsqlDbType.Text, succeeded ? (object)(id + "-analytics") : DBNull.Value);
            command.Parameters.AddWithValue("failure", NpgsqlDbType.Text, succeeded ? DBNull.Value : (object)"fixture-kpi-failure");
            await command.ExecuteNonQueryAsync();
            return id;
        }
    }
}
