namespace OrgPilot.BackgroundWorker.Modules.Reporting;

/// <summary>Reads predecessor state and persists immutable daily analytics results.</summary>
public interface IDailyAnalyticsRunStore
{
    Task<DailyAnalyticsState> ReadStateAsync(string resultId, CancellationToken cancellationToken);

    /// <summary>Persists the complete result atomically and verifies content when the result already exists.</summary>
    Task SaveAsync(DailyAnalyticsResult result, CancellationToken cancellationToken);
}
