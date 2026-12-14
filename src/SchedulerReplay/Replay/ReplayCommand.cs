using Microsoft.Extensions.Logging;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.SchedulerReplay;

internal sealed class ReplayCommand(RunStatusClient client, TimeProvider time, ILogger<ReplayCommand> logger,
    ReplayDayBudget budget)
{
    public async Task<int> RunAsync(int first, int last, CancellationToken cancellationToken)
    {
        var calendar = await client.ReadCalendarAsync(cancellationToken);
        if (first < 0 || last < first || last > calendar.LastDropDay)
        {
            throw new ArgumentOutOfRangeException(nameof(last), $"Replay requires a range within 0–{calendar.LastDropDay}.");
        }

        var missingReportCoverage = false;
        for (var day = first; day <= last; day++)
        {
            var cutoff = calendar.CutoffFor(day);
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(budget.Seconds + 2 * DurableJobPolicy.PollSeconds), time);
            using var dayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            var token = dayCancellation.Token;
            try
            {
                var status = await client.ReadDayAsync(calendar, day, token)
                    ?? await client.StartDayAsync(calendar, day, token);
                var runId = status.RunId;
                while (true)
                {
                    EnsurePinnedDay(status, runId, day, cutoff);
                    if (status.State is "succeeded" or "incomplete")
                    {
                        break;
                    }

                    await Task.Delay(TimeSpan.FromSeconds(DurableJobPolicy.PollSeconds), time, token);
                    status = await client.ReadDayAsync(calendar, day, token)
                        ?? throw new InvalidDataException("The Backend API lost a committed replay run.");
                }

                logger.LogInformation("Replay drop {Day}, cutoff {Cutoff}, run {RunId}, state {State}.",
                    day, cutoff, runId, status.State);
                if (status.State == "incomplete")
                {
                    var failure = status.Stages.FirstOrDefault(stage => stage.State == "failed");
                    if (failure is not null && status.Stages.Where(stage => stage.State == "failed")
                        .All(stage => stage.Stage is "report-publication" or "qa-export") &&
                        status.Stages.Any(stage => stage.Stage == ReplayStages.ReportEvidence && stage.State == "succeeded"))
                    {
                        missingReportCoverage = true;
                        logger.LogError("Replay drop {Day} has incomplete report coverage.", day);
                        continue;
                    }

                    logger.LogError("Replay stopped at drop {Day}, stage {Stage}, reason {Reason}.",
                        day, failure?.Stage, failure?.Failure);
                    return 1;
                }
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                logger.LogError("Replay drop {Day} did not reach a terminal state within the day budget.", day);
                return 1;
            }
        }

        return missingReportCoverage ? 1 : 0;
    }

    private static void EnsurePinnedDay(ReplayStatus status, string runId, int day, DateOnly cutoff)
    {
        if (status.RunId != runId || status.DropDay != day || status.Cutoff != cutoff ||
            status.State is not ("queued" or "succeeded" or "incomplete"))
        {
            throw new InvalidDataException("The replay run status differs from the pinned run or calendar.");
        }
    }
}
