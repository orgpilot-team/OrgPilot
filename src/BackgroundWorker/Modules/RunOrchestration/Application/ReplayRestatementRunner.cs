using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackgroundWorker.Modules.RunOrchestration;

// Rebuild historical snapshots using original configuration and later knowledge.
// Corrected signal state is chained within the restatement, never installed over the original chain.
internal sealed class ReplayRestatementRunner(NpgsqlDataSource data, IIngestionBatchStore batches,
    DailyKpiProcessor kpis, DailyAnalyticsProcessor analytics)
{
    internal async Task RebuildAsync(ReplayRun run, string batchId, CancellationToken token)
    {
        if (run.DropDay == 0) return;
        var history = await batches.ReadManyAsync([.. run.EarlierBatchIds, batchId], token);
        var last = history.Single(batch => batch.Id == batchId);
        if (AffectedFrom(history.Where(batch => batch.Id != batchId), last, run.Cutoff) is not { } affectedFrom)
            return;

        var rows = new List<(string Run, string Snapshot, string? Previous)>();
        await using (var command = data.CreateCommand("""
            SELECT r.id,s.result,r.plan->>'PreviousAnalyticsId'
            FROM run_control.runs r
            JOIN run_control.jobs s ON s.run_id=r.id AND s.stage='snapshot' AND s.state='succeeded'
            JOIN run_control.jobs e ON e.run_id=r.id AND e.stage='report-evidence' AND e.state='succeeded'
            WHERE r.replay_id=@replay AND r.drop_day < @day AND r.state='succeeded'
              AND (r.plan->>'Cutoff')::date >= @from
            ORDER BY r.drop_day
            """))
        {
            command.Parameters.AddWithValue("replay", run.ReplayId);
            command.Parameters.AddWithValue("day", run.DropDay);
            command.Parameters.AddWithValue("from", affectedFrom);
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
                rows.Add((reader.GetString(0),reader.GetString(1),reader.IsDBNull(2) ? null : reader.GetString(2)));
        }

        string? predecessor = null;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var restored = await kpis.RestateAsync(row.Snapshot, history, token);
            var results = await kpis.CalculateAsync(restored, token);
            var rebuilt = await analytics.BuildReplayAsync(restored, results, predecessor ?? row.Previous,run.ReplayId,token);
            var reason = $"late-or-corrected-source:{affectedFrom:yyyy-MM-dd}:knowledge-drop-{run.DropDay}";
            await using var save = data.CreateCommand("""
                INSERT INTO run_control.restatement_results(run_id,original_run_id,result_id,original_snapshot_id,reason)
                VALUES(@run,@original,@result,@snapshot,@reason) ON CONFLICT DO NOTHING
                """);
            save.Parameters.AddWithValue("run",run.Id);
            save.Parameters.AddWithValue("original",row.Run);
            save.Parameters.AddWithValue("result",rebuilt.Id);
            save.Parameters.AddWithValue("snapshot",row.Snapshot);
            save.Parameters.AddWithValue("reason",reason);
            await save.ExecuteNonQueryAsync(token);
            await using var verify = data.CreateCommand("""
                SELECT EXISTS(SELECT 1 FROM run_control.restatement_results
                    WHERE run_id=@run AND original_run_id=@original AND result_id=@result
                      AND original_snapshot_id=@snapshot AND reason=@reason)
                """);
            foreach (var name in new[] {"run","original","result","snapshot","reason"})
                verify.Parameters.AddWithValue(name,save.Parameters[name].Value!);
            if (await verify.ExecuteScalarAsync(token) is not true)
                throw new InvalidDataException("Restatement receipt conflicts with pinned reconstruction.");
            predecessor = rebuilt.Id;
        }
    }

    // Only new knowledge that changes a historical effective date can trigger a reconstruction.
    internal static DateOnly? AffectedFrom(IEnumerable<IngestionBatch> earlierBatches,
        IngestionBatch last, DateOnly cutoff)
    {
        var earlier = earlierBatches.SelectMany(batch => batch.Facts)
            .GroupBy(fact => (fact.Source, fact.Key)).ToDictionary(group => group.Key, group => group.ToArray());
        var changed = new List<DateOnly>();
        foreach (var fact in last.Facts)
        {
            var known = earlier.GetValueOrDefault((fact.Source,fact.Key)) ?? [];
            if (known.Any(old => old.ValuesJson == fact.ValuesJson)) continue;
            if (fact.EffectiveDate < cutoff) changed.Add(fact.EffectiveDate);
            changed.AddRange(known.Where(old => old.EffectiveDate < cutoff).Select(old => old.EffectiveDate));
        }
        return changed.Count == 0 ? null : changed.Min();
    }
}
