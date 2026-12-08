using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackgroundWorker.Modules.RunOrchestration;

internal sealed class ReplayStageExecutor(IngestionCoordinator intake, IIngestionBatchStore batches,
    DailyKpiProcessor kpis, IKpiRegistry registry, DailyAnalyticsProcessor analytics, ReplayRestatementRunner restatements)
{
    public async Task<string> ExecuteAsync(ReplayClaim claim, CancellationToken cancellationToken)
    {
        var run = claim.Run;
        switch (claim.Stage)
        {
            case ReplayStages.Intake:
                var batch = await intake.ReadAsync(run.Drop, run.Cutoff, cancellationToken);
                await batches.SaveAsync(batch, cancellationToken);
                return batch.Id;
            case ReplayStages.Snapshot:
                var batchIds = run.EarlierBatchIds.Append(claim.Results[ReplayStages.Intake]).ToArray();
                var history = await batches.ReadManyAsync(batchIds, cancellationToken);
                var prepared = await kpis.PrepareAsync(run.Sources, run.DropDay + 1, run.Cutoff, run.Configuration,
                    history, Math.Max(1, run.DropDay), cancellationToken);
                return prepared.Projection.Snapshot.Id;
            case ReplayStages.Kpis:
                var snapshotId = claim.Results[ReplayStages.Snapshot];
                var projection = await kpis.ReloadAsync(snapshotId, cancellationToken);
                var calculated = await kpis.CalculateAsync(projection, cancellationToken);
                return Fingerprint(calculated);
            case ReplayStages.ReportEvidence:
                var stored = await kpis.ReloadAsync(claim.Results[ReplayStages.Snapshot], cancellationToken);
                var results = await registry.ReadRunsAsync(stored.Snapshot.Id, cancellationToken);
                if (Fingerprint(results) != claim.Results[ReplayStages.Kpis])
                {
                    throw new InvalidDataException("The persisted KPI runs differ from the job receipt.");
                }

                var evidence = run.RequiresManagerInteractions
                    ? await analytics.BuildReplayAsync(stored,results,run.PreviousAnalyticsId,run.ReplayId,cancellationToken)
                    : await analytics.BuildAsync(stored, results, run.PreviousAnalyticsId, [], cancellationToken);
                if (run.RequiresManagerInteractions)
                    await restatements.RebuildAsync(run, claim.Results[ReplayStages.Intake], cancellationToken);
                return evidence.Id;
            default:
                throw new InvalidDataException("The run contains an unsupported stage.");
        }
    }

    private static string Fingerprint(IEnumerable<KpiRun> runs) =>
        IntakeFingerprint.Of(runs.OrderBy(run => run.KpiId, StringComparer.Ordinal)
            .Select(run => new { run.QueryId, run.ResultHash }).ToArray());
}
