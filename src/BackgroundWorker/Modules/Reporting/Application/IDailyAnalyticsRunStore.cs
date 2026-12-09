namespace OrgPilot.BackgroundWorker.Modules.Reporting;

/// <summary>Reads predecessor state and persists immutable daily analytics results.</summary>
public interface IDailyAnalyticsRunStore
{
    Task<DailyAnalyticsState> ReadStateAsync(string resultId, CancellationToken cancellationToken);

    /// <summary>Commits the shared result and each manager's report independently, verifying existing content.</summary>
    /// <exception cref="IncompleteManagerReportsException">One or more manager reports could not be saved.</exception>
    Task SaveAsync(DailyAnalyticsResult result, CancellationToken cancellationToken,
        IReadOnlyList<ReportChartSet>? chartSets = null);
}
