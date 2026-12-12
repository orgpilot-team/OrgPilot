namespace OrgPilot.BackendApi.Modules.PublicationDelivery.Persistence.Models;

internal sealed class ReportPublishedVersionsRow
{
    public string VersionRef { get; set; } = null!;
    public string ReplayId { get; set; } = null!;
    public string RunId { get; set; } = null!;
    public string ReportId { get; set; } = null!;
    public int ReportDay { get; set; }
    public string ManagerId { get; set; } = null!;
    public string ScopeId { get; set; } = null!;
    public string SnapshotId { get; set; } = null!;
    public string OrganizationVersion { get; set; } = null!;
    public string PolicyVersion { get; set; } = null!;
    public string ConfigurationVersion { get; set; } = null!;
    public string VersionKind { get; set; } = null!;
    public string? PredecessorRef { get; set; }
    public string ValidationReceiptRef { get; set; } = null!;
    public string PayloadJson { get; set; } = null!;
    public string ContentHash { get; set; } = null!;
    public string TraceId { get; set; } = null!;
    public DateTimeOffset PublishedAt { get; set; }
    public string? OriginalRef { get; set; }
    public string? RestatementReason { get; set; }
    public string? ChartBundleJson { get; set; }
    public string? ProposalSourcesJson { get; set; }
    public string? ChartBundleHash { get; set; }
}
