using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Foundation.Replay;

public static class DurableJobPolicy
{
    public const int DaySeconds = 300;
    public const int LeaseSeconds = 30;
    public const int HeartbeatSeconds = 10;
    public const int PollSeconds = 2;
    public const int RetrySeconds = 2;
    public const int MaximumAttempts = 2;
}

public sealed class ReplayDayBudget
{
    public ReplayDayBudget(int seconds)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(seconds, DurableJobPolicy.DaySeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(seconds, 3600);
        Seconds = seconds;
    }

    public int Seconds { get; }
}

public static class ReplayStages
{
    public const string Intake = "intake";
    public const string Snapshot = "snapshot";
    public const string Kpis = "kpis";
    public const string ReportEvidence = "report-evidence";
}

public sealed record ReplayRun(string Id, string ReplayId, int DropDay, DateOnly Cutoff, DateOnly BusinessDate,
    PinnedDrop Drop, SnapshotInputReferences Sources, ConfigurationVersionReferences Configuration,
    IReadOnlyList<string> EarlierBatchIds, string? PreviousAnalyticsId, ArchiveReference? Script,
    IReadOnlyList<ReplayInputReceipt> Inputs,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool RequiresManagerInteractions = false);

public sealed record ReplayInputReceipt(string Id, int Position, string Kind, string State, string? CandidateId);

public sealed record ReplayStatus(string RunId, int DropDay, DateOnly Cutoff, string State,
    IReadOnlyList<ReplayStageStatus> Stages, IReadOnlyList<ReplayInputReceipt> Inputs);

public sealed record ReplayStageStatus(string Stage, string State, string? Result, string? Failure, int Attempts);

public sealed record ReplayClaim(ReplayRun Run, string Stage, int Attempt, DateTime DeadlineUtc,
    IReadOnlyDictionary<string, string> Results, string TraceParent);
