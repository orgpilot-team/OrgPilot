using System.Security.Cryptography;
using System.Text.Json;

namespace OrgPilot.Foundation.Replay;

public sealed record ReplayCommandProfile(string Version, string ScriptSha256, IReadOnlyList<ReplayCommandGrant> Grants, bool Synthetic = false)
{
    public static async Task<ReplayCommandProfile> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var result = await JsonSerializer.DeserializeAsync<ReplayCommandProfile>(stream,
            new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken);
        if (result is null || string.IsNullOrWhiteSpace(result.Version) || result.Grants is null ||
            result.Grants.Select(grant => grant.InputId).Distinct(StringComparer.Ordinal).Count() != result.Grants.Count ||
            result.Synthetic && !result.Version.StartsWith("synthetic-", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Invalid evaluation command profile.");
        }

        return result;
    }

    public bool MatchesScript(JsonElement script) =>
        ScriptSha256 == Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(script)));
}

public sealed record ReplayCommandGrant(string InputId, int Day, string Actor, string Scope, string Kind,
    string[]? OrderedKpis, ReplayWarningChange? Warning, ReplayOrganizationChange? Organization,
    ReplayDecisionGrant? Decision = null);

// A trusted, explicitly supplied evaluation record. It does not assert that a
// production user executed a decision, and no missing receipt is synthesized.
public sealed record ReplayDecisionGrant(string DecisionId, string[] AffectedScopes, string ConfirmedBy,
    Guid ConfirmationCommandId, DateTimeOffset ConfirmedAt, DateOnly Deadline,
    ReplayDecisionMetric Target, int MeasurementDays, ReplayDecisionMetric Guardrail,
    ReplayDecisionComparison? Comparison, ReplayDecisionTask[] Tasks, ReplayDecisionTaskReceipt[] Receipts);

public sealed record ReplayDecisionMetric(string KpiId,string EntityId,decimal Value,string Comparison,string DefinitionId);
public sealed record ReplayDecisionComparison(string Method,string KpiId,string EntityId,string DefinitionId);
public sealed record ReplayDecisionTask(Guid Id,string Action,string ScopeId,string AssigneeId,DateTimeOffset DueAt,
    Guid? PrerequisiteId,bool StartsMeasurement);
public sealed record ReplayDecisionTaskReceipt(Guid TaskId,Guid CommandId,string ActorId,string Status,
    DateTimeOffset RecordedAt,DateTimeOffset? ExecutedAt,string? EvidenceReference);

public sealed record ReplayWarningChange(string KpiId, string EntityId, decimal Previous, decimal Value);
public sealed record ReplayOrganizationChange(string Team, string Unit, string Manager, string[] Staff);
