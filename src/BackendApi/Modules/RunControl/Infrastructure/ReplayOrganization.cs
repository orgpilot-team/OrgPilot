using System.Globalization;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed class ReplayOrganization(IProtectedFileArchive archive)
{
    public async Task<OrganizationRevision> ResolveAsync(SnapshotInputReferences sources, ActiveConfiguration active,
        int cutoffDay, CancellationToken cancellationToken)
    {
        var candidate = active.Candidates.SingleOrDefault(candidate => candidate.Kind == CandidateKind.Organization);
        if (candidate is not null)
        {
            return JsonSerializer.Deserialize<OrganizationRevision>(candidate.PayloadJson)
                ?? throw new InvalidDataException("The active organization revision is missing.");
        }

        var units = await ReadAsync(sources.Units, 4, cancellationToken);
        var teams = await ReadAsync(sources.Teams, 6, cancellationToken);
        var managers = await ReadAsync(sources.Managers, 6, cancellationToken);
        var staff = await ReadAsync(sources.Staff, 5, cancellationToken);
        return new(units.Select(row => new OrganizationUnit(row[0], row[2] == "" ? null : row[2], row[3])).ToArray(),
            teams.Where(row => IsEffective(row[4], cutoffDay))
                .Select(row => new OrganizationTeam(row[0], row[2], row[3])).ToArray(),
            managers.Where(row => IsEffective(row[5], cutoffDay))
                .Select(row => new OrganizationManager(row[0], row[2])).ToArray(),
            staff.Where(row => IsEffective(row[3], cutoffDay) && (row[4] == "" || IsEffective(cutoffDay, row[4])))
                .Select(row => new OrganizationStaff(row[0], row[2])).ToArray());
    }

    internal async Task<IReadOnlyDictionary<string, string>> ReadScopeLabelsAsync(
        SnapshotInputReferences sources, OrganizationRevision organization, CancellationToken token)
    {
        var active = organization.Units.Select(x => x.Id).Concat(organization.Teams.Select(x => x.Id)).ToHashSet();
        var rows = (await ReadAsync(sources.Units, 4, token)).Concat(await ReadAsync(sources.Teams, 6, token));
        return rows.Where(row => active.Contains(row[0])).ToDictionary(row => row[0], row => row[1]);
    }

    public static bool Covers(OrganizationRevision organization, string scope, string resource)
    {
        var current = organization.Teams.SingleOrDefault(team => team.Id == resource)?.UnitId ?? resource;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (seen.Add(current))
        {
            if (current == scope || resource == scope)
            {
                return true;
            }

            if (organization.Units.SingleOrDefault(unit => unit.Id == current)?.ParentId is not { } parent)
            {
                return false;
            }

            current = parent;
        }

        return false;
    }

    private static bool IsEffective(string from, int day) =>
        int.Parse(from, CultureInfo.InvariantCulture) <= day;

    private static bool IsEffective(int day, string through) =>
        day <= int.Parse(through, CultureInfo.InvariantCulture);

    private async Task<List<string[]>> ReadAsync(ArchiveReference reference, int width,
        CancellationToken cancellationToken)
    {
        await using var stream = await archive.OpenVerifiedAsync(reference, cancellationToken);
        using var csv = new TextFieldParser(stream);
        csv.SetDelimiters(",");
        if (csv.ReadFields()?.Length != width)
        {
            throw new InvalidDataException("Invalid pinned replay organization header.");
        }

        var rows = new List<string[]>();
        while (!csv.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (csv.ReadFields() is not { } row || row.Length != width)
            {
                throw new InvalidDataException("Invalid pinned replay organization row.");
            }

            rows.Add(row);
        }

        return rows;
    }
}
