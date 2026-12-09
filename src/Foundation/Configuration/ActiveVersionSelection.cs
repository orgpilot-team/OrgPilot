namespace OrgPilot.Foundation.Configuration;

public enum CandidateKind
{
    KpiDefinition, Organization, ManagerPriority, SharedVisualization
}

public interface IConfigurationVersionCandidate
{
    CandidateKind Kind
    {
        get;
    }
    string Key
    {
        get;
    }
    int EffectiveDay
    {
        get;
    }
    string CommandId
    {
        get;
    }
}

public static class ActiveVersionSelection
{
    public static T[] Select<T>(int businessDay, IEnumerable<T> approved) where T : IConfigurationVersionCandidate
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(businessDay, 1);
        return approved.Where(candidate => candidate.Kind != CandidateKind.SharedVisualization && candidate.EffectiveDay <= businessDay)
            .GroupBy(candidate => (candidate.Kind, candidate.Key))
            .Select(group => group.OrderByDescending(candidate => candidate.EffectiveDay)
                .ThenByDescending(candidate => candidate.CommandId, StringComparer.Ordinal).First())
            .OrderBy(candidate => candidate.Kind).ThenBy(candidate => candidate.Key, StringComparer.Ordinal).ToArray();
    }
}
