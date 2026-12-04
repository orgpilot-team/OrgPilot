namespace OrgPilot.BackendApi.Modules.AnalysisCoordination;

internal interface IAgentJobRepository
{
    // Plans are topologically ordered and commit as a single transaction.
    Task<IReadOnlyList<string>> CommitAsync(IReadOnlyList<PreparedAgentJob> jobs, CancellationToken cancellationToken);

    Task<LeasedAgentContext?> ReadLeasedContextAsync(AgentJobFence fence, CancellationToken cancellationToken);

    Task<int> ReconcileAsync(CancellationToken cancellationToken);
}
