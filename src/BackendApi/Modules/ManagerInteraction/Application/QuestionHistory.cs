using OrgPilot.BackendApi.Modules.AnalysisCoordination;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record StoredQuestionHistory(string JobId, DateTimeOffset CreatedAt, TrustedAgentJobContext Context);
internal sealed record QuestionHistoryItem(string JobId, string QuestionId, string ConversationId,
    string Text, string ScopeId, string SnapshotId, DateTimeOffset CreatedAt, string Resource,
    string? ReportVersionRef = null, string? ReportSelectedText = null);
internal sealed record QuestionHistoryPage(string ManagerId, string OrganizationVersion, string PolicyVersion,
    IReadOnlyList<QuestionHistoryItem> Items, DateTimeOffset? NextBeforeCreatedAt, string? NextBeforeJobId);
internal sealed class QuestionSnapshotConflictException : Exception { }
