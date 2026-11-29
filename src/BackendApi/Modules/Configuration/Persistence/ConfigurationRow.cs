using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.Configuration;

public sealed class ConfigurationRow
{
    public string Id { get; init; } = null!;
    public string CommandId { get; init; } = null!;
    public int EffectiveDay
    {
        get; init;
    }
    public CandidateKind Kind
    {
        get; init;
    }
    public string Key { get; init; } = null!;
    public int SubmittedDay
    {
        get; init;
    }
    public string ActorId { get; init; } = null!;
    public string PayloadJson { get; init; } = null!;
    public string TraceId { get; init; } = null!;

    public ConfigurationCandidate ToCandidate() =>
        new(Id, Kind, Key, SubmittedDay, EffectiveDay, ActorId, CommandId, PayloadJson);
}
