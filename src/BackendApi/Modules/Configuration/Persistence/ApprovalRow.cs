namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ApprovalRow
{
    public string CandidateId { get; init; } = null!;
    public int ApprovedDay
    {
        get; init;
    }
    public string ActorId { get; init; } = null!;
    public string ValidationReference { get; init; } = null!;
    public string TraceId { get; init; } = null!;
}
