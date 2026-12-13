namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Explicit allowlist: never publish internal Runtime, Replay, provisioning credentials or
// unnamed routes merely because they share the same host.
internal static class WebProductOperations
{
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "GetAccountSession",
        "GetReportVersions",
        "GetReportVersion",
        "GetDashboardAvailableDates",
        "GetDashboardHierarchy",
        "GetHomeHealth",
        "GetHomeSignals",
        "GetDashboardCatalog",
        "GetDashboardScope",
        "GetDashboardWorkload",
        "GetDashboardMetricHistory",
        "GetDashboardPeriodComparison",
        "GetDashboardSalesTarget",
        "GetWorkflowState",
        "SubmitManagerQuestion",
        "GetManagerQuestionStatus",
        "GetManagerQuestionHistory",
        "SubmitManagerDocument",
        "GetManagerDocumentStatus",
        "ReviseManagerDocument",
        "AdoptManagerDocument",
        "GetDecisionWorklist",
        "GetDecisionDetails",
        "GetDecisionImpact",
        "ProposeDecision",
        "AdoptReportDecision",
        "CloseSignal",
        "ReferSignal",
        "ReviewDecision",
        "UpdateDecisionTask",
        "GetConfigurationAccess",
        "PreviewManagerPriority",
        "ConfirmManagerPriority",
        "PreviewKpiThreshold",
        "ConfirmKpiThreshold",
        "PreviewOrganizationRevision",
        "ConfirmOrganizationRevision",
        "PreviewManagedKpi",
        "ConfirmManagedKpi",
        "GetManagementOrganization",
        "GetManagementKpis",
        "PreviewKpiAvailability",
        "ConfirmKpiAvailability",
        "GetSharedKpiVisualization",
        "PreviewSharedKpiVisualization",
        "ConfirmSharedKpiVisualization",
        "PreviewNativeKpiSql",
        "GetDashboardAdditionalKpis",
        "GetScopedEvidence",
        "GetPinnedEvidenceSource",
    };

    internal static bool Contains(string? name) => name is not null && Names.Contains(name);
}
