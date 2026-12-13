namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record DecisionHistoryEntry(int Revision, int CardVersion, string Status, string? ReviewAction,
    string ActorId, DateTimeOffset RecordedAt, string? Feedback);
internal sealed record DecisionSourceDetails(string Availability, string? Type, string? Reference, string? ReportId,
    string? ReportVersionRef, string? DocumentRef, string? SelectedOptionId, string? ProblemStatement,
    string? Rationale, string? ExpectedImpact, string? Risk, string? Cost, decimal? Confidence,
    IReadOnlyList<string>? EvidenceRefs, IReadOnlyList<DocumentFragmentRef>? DocumentFragments)
{
    internal static DecisionSourceDetails Empty(string availability, string? type = null) =>
        new(availability, type, null, null, null, null, null, null, null, null, null, null, null, null, null);
}
internal sealed record DecisionDetailsResponse(DecisionWorkItem Decision, string ContentAvailability, string? AuthorId,
    string? AuthorDisplayName, DateTimeOffset? CreatedAt, DecisionSourceDetails Source,
    string PlanCoverage, int VisibleTaskCount, string HistoryCoverage, IReadOnlyList<DecisionHistoryEntry> History);
internal sealed record StoredDecisionRevision(int Revision, string ActorId, DateTimeOffset RecordedAt,
    DecisionFollowUp State);
