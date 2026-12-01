using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

// Audit events are the single immutable record of an authorized decision. The Audit Service owns
// normalization, redaction and correlation; callers supply only what the event contract allows.
internal enum AuditEventKind { EvidenceRead, CommandDecision, EvidenceDelivery }

internal sealed record AuditEvent(AuditEventKind Kind, string ManagerId, string SnapshotId,
    string OrganizationVersion, string PolicyVersion, string Resource, string Purpose, string ScopeId,
    string Outcome, string ResultHash, string? CommandId, string? QuestionId, string? ValidatedSql,
    string TraceId, string? ParentTraceId);

internal interface IAuditStore
{
    Task AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken);
}

internal sealed class AuditService(IAuditStore store)
{
    // Free text is never audited verbatim. Only values that match an approved shape survive.
    private static readonly char[] AllowedScope = ['_', '-', ':', '.'];
    private static readonly char[] AllowedMeasure = ['_', '-', '.'];

    internal async Task RecordAsync(AuditEvent auditEvent, CancellationToken cancellationToken)
    {
        await store.AppendAsync(Redact(auditEvent), cancellationToken);
    }

    internal static AuditEvent Redact(AuditEvent auditEvent) => auditEvent with
    {
        ScopeId = Clean(auditEvent.ScopeId, AllowedScope, 64),
        Resource = Clean(auditEvent.Resource, AllowedMeasure, 64),
        Purpose = Clean(auditEvent.Purpose, AllowedMeasure, 64),
        CommandId = auditEvent.CommandId is null ? null : Clean(auditEvent.CommandId, AllowedScope, 200),
        QuestionId = auditEvent.QuestionId is null ? null : Clean(auditEvent.QuestionId, AllowedScope, 100),
        ValidatedSql = auditEvent.ValidatedSql is { Length: <= 2048 } ? auditEvent.ValidatedSql : null,
        TraceId = Hex(auditEvent.TraceId),
        ParentTraceId = auditEvent.ParentTraceId is null ? null : Hex(auditEvent.ParentTraceId)
    };

    private static string Clean(string value, char[] allowed, int maximum)
    {
        if (value.Length is 0 or > 2048)
        {
            return "";
        }

        var builder = new StringBuilder(Math.Min(value.Length, maximum));
        foreach (var character in value)
        {
            if (builder.Length == maximum)
            {
                break;
            }

            if (char.IsAsciiLetterOrDigit(character) || allowed.Contains(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static string Hex(string value) =>
        value.Length == 32 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') ? value : "";

    internal static string HashOf<T>(T value) => Convert.ToHexStringLower(
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static string CurrentTraceId() =>
        Activity.Current?.TraceId.ToHexString() ?? ActivityTraceId.CreateRandom().ToHexString();
}
