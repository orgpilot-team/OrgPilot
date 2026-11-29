using System.Security.Cryptography;
using System.Text.Json;

namespace OrgPilot.Foundation.Replay;

public sealed record ReplayCommandProfile(string Version, string ScriptSha256, IReadOnlyList<ReplayCommandGrant> Grants)
{
    public static async Task<ReplayCommandProfile> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var result = await JsonSerializer.DeserializeAsync<ReplayCommandProfile>(stream,
            new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken);
        if (result is null || string.IsNullOrWhiteSpace(result.Version) || result.Grants is null ||
            result.Grants.Select(grant => grant.InputId).Distinct(StringComparer.Ordinal).Count() != result.Grants.Count)
        {
            throw new InvalidDataException("Invalid evaluation command profile.");
        }

        return result;
    }

    public bool MatchesScript(JsonElement script) =>
        ScriptSha256 == Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(script)));
}

public sealed record ReplayCommandGrant(string InputId, int Day, string Actor, string Scope, string Kind,
    string[]? OrderedKpis, ReplayWarningChange? Warning, ReplayOrganizationChange? Organization);

public sealed record ReplayWarningChange(string KpiId, string EntityId, decimal Previous, decimal Value);
public sealed record ReplayOrganizationChange(string Team, string Unit, string Manager, string[] Staff);
