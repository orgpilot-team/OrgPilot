using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackgroundWorker.Modules.Reporting;

public interface IScopedEvidenceProjectionStore
{
    Task SaveAsync(ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, IReadOnlyList<WorkflowObservation> workflows, OrganizationRevision organization,
        CancellationToken cancellationToken);

    Task<bool> SaveWorkflowControlAsync(ProjectionData projection, IReadOnlyDictionary<string, KpiDefinition> definitions,
        IReadOnlyList<KpiRun> runs, IReadOnlyList<WorkflowStageRule> rules, OrganizationRevision organization,
        CancellationToken cancellationToken) => Task.FromResult(false);
}
