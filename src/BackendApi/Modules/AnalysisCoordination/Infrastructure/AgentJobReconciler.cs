using Npgsql;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

internal sealed class AgentJobReconciler(IAgentJobRepository repository, ILogger<AgentJobReconciler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(DurableJobPolicy.PollSeconds));
        do
        {
            try
            {
                var changed = await repository.ReconcileAsync(stoppingToken);
                if (changed > 0)
                {
                    logger.LogInformation("Reconciled {JobCount} Agent Jobs.", changed);
                }
            }
            catch (NpgsqlException ex) when (ex.IsTransient && !stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Agent Job reconciliation is temporarily unavailable.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
