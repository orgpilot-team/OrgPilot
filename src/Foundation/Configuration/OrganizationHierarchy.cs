namespace OrgPilot.Foundation.Configuration;

/// <summary>A configurable organizational level identity, not a management role or an access grant.</summary>
public sealed record OrganizationLevelDefinition(string Id, string NameFa, int Order);

public sealed record OrganizationHierarchyNode(string Id, string? ParentId, string LevelId,
    string PresentationClassification);

public static class OrganizationHierarchy
{
    public const string OrganizationLevel = "organization";
    public const string UnitLevel = "unit";
    public const string TeamLevel = "team";

    public static IReadOnlyList<OrganizationLevelDefinition> DefaultLevels { get; } =
        Array.AsReadOnly<OrganizationLevelDefinition>(
            [new(OrganizationLevel, "سازمان", 0), new(UnitLevel, "واحد", 1), new(TeamLevel, "تیم", 2)]);

    // Legacy revisions predate explicit level metadata. Interpret them without changing stored bytes.
    public static IReadOnlyList<OrganizationLevelDefinition> Levels(OrganizationRevision revision) =>
        revision.LevelDefinitions ?? DefaultLevels;

    public static IReadOnlyList<OrganizationHierarchyNode> Nodes(OrganizationRevision revision) =>
        revision.Units.Select(unit => new OrganizationHierarchyNode(unit.Id, unit.ParentId,
                unit.LevelId ?? (unit.ParentId is null ? OrganizationLevel : UnitLevel),
                unit.ParentId is null ? "root" : "intermediate"))
            .Concat(revision.Teams.Select(team => new OrganizationHierarchyNode(team.Id, team.UnitId,
                team.LevelId ?? TeamLevel, "terminal")))
            .OrderBy(node => node.Id, StringComparer.Ordinal).ToArray();

    // There is deliberately no maximum hierarchy depth or level count of three.
    // Repeating an intermediate level across a deeper parent-child chain is allowed.
    public static bool HasValidLevels(OrganizationRevision revision)
    {
        var levels = Levels(revision);
        if (levels.Count == 0 || levels.Any(level => level is null ||
                !ValidId(level.Id) || string.IsNullOrWhiteSpace(level.NameFa) ||
                level.NameFa.Length > 100 || level.NameFa.Any(char.IsControl) || level.Order < 0) ||
            levels.Select(level => level.Id).Distinct(StringComparer.Ordinal).Count() != levels.Count ||
            levels.Select(level => level.Order).Distinct().Count() != levels.Count)
        {
            return false;
        }

        var order = levels.ToDictionary(level => level.Id, level => level.Order, StringComparer.Ordinal);
        var nodes = Nodes(revision);
        if (nodes.Select(node => node.Id).Distinct(StringComparer.Ordinal).Count() != nodes.Count ||
            nodes.Any(node => !order.ContainsKey(node.LevelId)))
        {
            return false;
        }
        var byId = nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            if (node.ParentId is { } parent &&
                (!byId.TryGetValue(parent, out var parentNode) ||
                    parentNode.PresentationClassification == "terminal" ||
                    order[parentNode.LevelId] > order[node.LevelId]))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ValidId(string? id) => id is { Length: >= 1 and <= 100 } &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}
