using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed class RunCoordinator(IReplayRunStore store, ConfigurationVersionReader configuration,
    IProtectedFileArchive archive, ScriptedConfiguration scripted, ReplayDecisionInputs decisions)
{
    public Task<ReplayStatus> StartAsync(EvaluationInputs inputs, int dropDay, CancellationToken cancellationToken) =>
        store.ExecuteStartAsync(inputs.Calendar.ReplayId, token => StartPinnedDayAsync(inputs, dropDay, token),
            cancellationToken);

    private async Task<ReplayStatus> StartPinnedDayAsync(EvaluationInputs inputs, int dropDay,
        CancellationToken cancellationToken)
    {
        var replayId = inputs.Calendar.ReplayId;
        var existing = await store.ReadAsync(replayId, dropDay, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var history = await store.ReadHistoryAsync(replayId, dropDay, cancellationToken);
        var cutoff = inputs.Calendar.CutoffFor(dropDay);
        var reportDay = dropDay + 1;
        var pinned = await PinnedDrop.PinAsync(inputs.Root, dropDay, archive, cancellationToken);
        var inputReceipts = dropDay == 0 ? [] : await scripted.ApplyAsync(inputs, dropDay,
            await configuration.ResolveAsync(dropDay, replayId, cancellationToken), cancellationToken);
        if (inputs.RequiresManagerInteractions && dropDay > 0)
        {
            // Configuration commands are deterministic predecessors, unlike publication artifacts.
            // Never advance an interaction-enabled replay by silently ignoring a missing grant.
            if (inputReceipts.Any(input => input.State == "awaiting-grant"))
            {
                throw new UnauthorizedAccessException("A required scripted configuration grant is missing.");
            }

            var applied = await decisions.ApplyAsync(inputs,dropDay,cancellationToken);
            inputReceipts = inputReceipts.Select(input => applied.TryGetValue(input.Id,out var decision)
                ? input with { State = "applied", CandidateId = decision } : input).ToArray();
        }
        var active = ConfigurationVersionReader.References(
            await configuration.ResolveAsync(reportDay, replayId, cancellationToken));
        var run = new ReplayRun("", replayId, dropDay, cutoff, cutoff.AddDays(1), pinned, inputs.Sources, active,
            history.BatchIds, history.AnalyticsId, inputs.Script, inputReceipts, inputs.RequiresManagerInteractions);
        run = run with
        {
            Id = ConfigurationFingerprint.Of(run)
        };
        await store.InsertAsync(run, cancellationToken);
        return await store.ReadAsync(replayId, dropDay, cancellationToken)
            ?? throw new InvalidOperationException("The replay plan could not be reloaded.");
    }
}
