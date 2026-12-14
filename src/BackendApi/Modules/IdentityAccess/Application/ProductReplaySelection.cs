using System.Globalization;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal sealed record ProductReplaySelection(string ReplayId, int LastDropDay)
{
    internal static ProductReplaySelection? Bind(IConfiguration configuration, bool isDevelopment)
    {
        var replay = configuration["ProductApi:ReplayId"];
        var day = configuration["ProductApi:ReplayLastDropDay"];
        if (string.IsNullOrEmpty(replay) && string.IsNullOrEmpty(day)) return null;

        if (!isDevelopment || replay is not { Length: 64 } ||
            replay.Any(character => character is not (>= '0' and <= '9' or >= 'a' and <= 'f')) ||
            !int.TryParse(day, NumberStyles.None, CultureInfo.InvariantCulture, out var dropDay) ||
            dropDay == int.MaxValue)
        {
            throw new InvalidOperationException("A product replay selection requires Development, a replay fingerprint, and its last drop day.");
        }

        return new(replay, dropDay);
    }

    internal static bool IsCoveredByCurrentOrganization(OrganizationRevision replay, OrganizationRevision current) =>
        replay.Units.All(unit => current.Units.Any(approved => approved.Id == unit.Id &&
            approved.ParentId == unit.ParentId && approved.ManagerId == unit.ManagerId)) &&
        replay.Teams.All(team => current.Teams.Any(approved => approved.Id == team.Id &&
            approved.UnitId == team.UnitId && approved.ManagerId == team.ManagerId)) &&
        replay.Managers.All(current.Managers.Contains);
}
