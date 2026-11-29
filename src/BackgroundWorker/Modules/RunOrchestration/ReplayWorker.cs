using System.Diagnostics;
using Npgsql;
using OrgPilot.BackgroundWorker.Modules.Reporting;
using OrgPilot.BackgroundWorker.Persistence;
using OrgPilot.Foundation.Observability;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackgroundWorker.Modules.RunOrchestration;

internal sealed class ReplayWorker(ReplayJobStore store, IServiceScopeFactory scopes, TimeProvider time,
    ILogger<ReplayWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var worker = RunReadyJobsAsync(shutdown.Token);
        var reconciliation = ReconcileAsync(shutdown.Token);
        await Task.WhenAny(worker, reconciliation);
        await shutdown.CancelAsync();
        await Task.WhenAll(worker, reconciliation);
    }

    private async Task RunReadyJobsAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var claim = await store.ClaimAsync(stoppingToken);
                if (claim is not null)
                {
                    await RunAsync(claim, stoppingToken);
                    continue;
                }
            }
            catch (NpgsqlException ex) when (ex.IsTransient && !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Replay job store is temporarily unavailable.");
            }

            await Task.Delay(TimeSpan.FromSeconds(DurableJobPolicy.PollSeconds), time, stoppingToken);
        }
    }

    private async Task ReconcileAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(DurableJobPolicy.PollSeconds), time);
        do
        {
            try
            {
                await store.ReconcileAsync(stoppingToken);
            }
            catch (NpgsqlException ex) when (ex.IsTransient && !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Replay reconciliation is temporarily unavailable.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunAsync(ReplayClaim claim, CancellationToken stoppingToken)
    {
        ActivityContext.TryParse(claim.TraceParent, null, out var parent);
        using var activity = FoundationObservability.Activities.StartActivity("replay.stage", ActivityKind.Internal, parent);
        activity?.SetTag("replay.run_id", claim.Run.Id);
        activity?.SetTag("replay.stage", claim.Stage);
        activity?.SetTag("replay.attempt", claim.Attempt);
        var remaining = claim.DeadlineUtc - time.GetUtcNow().UtcDateTime;
        if (remaining <= TimeSpan.Zero)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(remaining, time);
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, deadline.Token);
        var heartbeat = RenewAsync(claim, execution);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var executor = scope.ServiceProvider.GetRequiredService<ReplayStageExecutor>();
            var result = await executor.ExecuteAsync(claim, execution.Token);
            await store.FinishAsync(claim, result, null, false, stoppingToken);
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested)
        {
            // PostgreSQL reconciles an expired lease even if this process shuts down.
        }
        catch (IncompleteManagerReportsException ex) when (!stoppingToken.IsCancellationRequested)
        {
            var reason = ex.StageFailure;
            logger.LogWarning("Replay run {RunId} analytics result {ResultId} has incomplete manager reports ({Reason}).",
                claim.Run.Id, ex.ResultId, reason);
            await store.FinishAsync(claim, null, reason, ex.CanRetry, stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            var retry = ex is NpgsqlException { IsTransient: true } or TimeoutException;
            var reason = retry ? "transient-error" : ex is InvalidDataException ? "invalid-input" : "stage-error";
            logger.LogWarning("Replay run {RunId} stage {Stage} attempt {Attempt} ended with {Reason} ({Type}).",
                claim.Run.Id, claim.Stage, claim.Attempt, reason, ex.GetType().Name);
            await store.FinishAsync(claim, null, reason, retry, stoppingToken);
        }
        finally
        {
            await execution.CancelAsync();
            await heartbeat;
        }
    }

    private async Task RenewAsync(ReplayClaim claim, CancellationTokenSource execution)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(DurableJobPolicy.HeartbeatSeconds), time);
            while (await timer.WaitForNextTickAsync(execution.Token))
            {
                if (!await store.RenewAsync(claim, execution.Token))
                {
                    await execution.CancelAsync();
                }
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested)
        {
        }
        catch (NpgsqlException ex) when (ex.IsTransient)
        {
            await execution.CancelAsync();
        }
    }
}
