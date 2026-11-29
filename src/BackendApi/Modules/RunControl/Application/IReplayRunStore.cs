using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal interface IReplayRunStore
{
    /// <summary>Serializes starts for one replay and commits the whole operation before returning its status.</summary>
    Task<ReplayStatus> ExecuteStartAsync(string replayId, Func<CancellationToken, Task<ReplayStatus>> start,
        CancellationToken cancellationToken);

    Task<ReplayStatus?> ReadAsync(string replayId, int day, CancellationToken cancellationToken);

    Task<(string[] BatchIds, string? AnalyticsId)> ReadHistoryAsync(string replayId, int day,
        CancellationToken cancellationToken);

    Task InsertAsync(ReplayRun run, CancellationToken cancellationToken);
}
