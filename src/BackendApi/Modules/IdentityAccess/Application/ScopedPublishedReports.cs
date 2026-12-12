namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Metadata and exact stored bytes are returned only through the existing report-package grant.
internal sealed record ScopedPublishedReportVersion(string VersionRef, string ReportId, int ReportDay,
    DateOnly DataThrough, string ScopeId, string SnapshotId, string OrganizationVersion, string PolicyVersion,
    string VersionKind, string? PredecessorRef, string? OriginalRef, string? RestatementReason,
    DateTimeOffset PublishedAt);

internal sealed record StoredPublishedReport(string PayloadJson, string ContentHash,
    string? ChartBundleJson, string? ChartBundleHash, string? ProposalSourcesJson = null);
