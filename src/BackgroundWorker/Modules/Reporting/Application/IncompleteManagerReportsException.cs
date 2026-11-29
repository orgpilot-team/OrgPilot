namespace OrgPilot.BackgroundWorker.Modules.Reporting;

public sealed record ManagerReportFailure(string ManagerId, string Reason, bool CanRetry);

public sealed class IncompleteManagerReportsException(string resultId, IReadOnlyList<ManagerReportFailure> failures)
    : Exception($"Daily analytics result {resultId} has incomplete manager reports: {Describe(failures)}.")
{
    public string ResultId { get; } = resultId;
    public IReadOnlyList<ManagerReportFailure> Failures { get; } = Array.AsReadOnly(failures.ToArray());
    public bool CanRetry => Failures.Any(failure => failure.CanRetry);
    public string StageFailure => $"manager-reports-incomplete:{Describe(Failures)}";

    private static string Describe(IEnumerable<ManagerReportFailure> failures) =>
        string.Join(",", failures.Select(failure => $"{failure.ManagerId}={failure.Reason}"));
}
