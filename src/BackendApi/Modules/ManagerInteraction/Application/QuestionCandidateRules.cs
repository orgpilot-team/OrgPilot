using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record QuestionCandidate(string Kind, string? Sql);

internal static class QuestionCandidateRules
{
    internal static QuestionCandidate? Parse(string mode, string payload, string? modelCompletion)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            var candidate = document.RootElement;
            if (candidate.ValueKind != JsonValueKind.Object || !Unique(candidate) ||
                Text(candidate, "kind") is not { } kind)
            {
                return null;
            }

            if (mode != "adhoc")
            {
                return mode is "registered" or "refused" or "refused-individual" &&
                    kind == mode && candidate.EnumerateObject().Count() == 1 && modelCompletion is null
                    ? new(kind, null) : null;
            }

            if (modelCompletion is null || candidate.EnumerateObject().Count() != 3 ||
                !Guid.TryParse(Text(candidate, "model_call_id"), out var callId) || callId == Guid.Empty ||
                !candidate.TryGetProperty("sql", out var sql))
            {
                return null;
            }

            using var completion = JsonDocument.Parse(modelCompletion);
            var generated = completion.RootElement;
            if (generated.ValueKind != JsonValueKind.Object || !Unique(generated) ||
                generated.EnumerateObject().Count() != 2 || Text(generated, "kind") != kind ||
                !generated.TryGetProperty("sql", out var originalSql) ||
                sql.ValueKind != originalSql.ValueKind)
            {
                return null;
            }

            return kind switch
            {
                "adhoc" when sql.ValueKind == JsonValueKind.String &&
                    sql.GetString() == originalSql.GetString() &&
                    DecisionFollowUpPolicy.HasText(sql.GetString(), 2048) => new(kind, sql.GetString()),
                "clarification" when sql.ValueKind == JsonValueKind.Null => new(kind, null),
                _ => null
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool Unique(JsonElement value) =>
        value.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() ==
        value.EnumerateObject().Count();

    private static string? Text(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;
}
