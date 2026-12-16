using System.Text.Json;
using OrgPilot.ChartPresentation.Contracts;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record QuestionCandidate(string Kind, string? Sql, ChartIntent? ProposedChart = null, string? Tool = null);

internal static class QuestionCandidateRules
{
    internal static QuestionCandidate? Parse(string mode, string payload, string? modelResponseContent)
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
                    kind == mode && candidate.EnumerateObject().Count() == 1 && modelResponseContent is null
                    ? new(kind, null) : null;
            }

            if (modelResponseContent is null ||
                candidate.EnumerateObject().Count() != (candidate.TryGetProperty("chart_intent", out _) ? 4 : 3) ||
                !Guid.TryParse(Text(candidate, "model_call_id"), out var callId) || callId == Guid.Empty ||
                !candidate.TryGetProperty("sql", out var sql))
            {
                return null;
            }

            using var response = JsonDocument.Parse(modelResponseContent);
            var generated = response.RootElement;
            if (generated.ValueKind == JsonValueKind.Object && generated.EnumerateObject().Count() == 1 &&
                Text(generated, "tool") is { } tool && candidate.EnumerateObject().Count() == 3)
            {
                return tool switch
                {
                    "overview" or "gap" or "diagnose_gap" or "recommend_gap" or "diagnose" or "recommend" when kind == "adhoc" &&
                        Text(candidate, "sql") == "SELECT scope_id, period, measure, value, source_query_id FROM metrics"
                        => new(kind, Text(candidate, "sql"), Tool: tool),
                    "deny" or "clarify" or "action" or "period" when kind == "clarification" && sql.ValueKind == JsonValueKind.Null
                        => new(kind, null, Tool: tool),
                    _ => null
                };
            }
            if (generated.ValueKind != JsonValueKind.Object || !Unique(generated) ||
                generated.EnumerateObject().Count() != (generated.TryGetProperty("chart_intent", out _) ? 3 : 2) || Text(generated, "kind") != kind ||
                !generated.TryGetProperty("sql", out var originalSql) ||
                sql.ValueKind != originalSql.ValueKind)
            {
                return null;
            }

            var proposedChart = ReadMatchingChart(candidate, generated);
            return kind switch
            {
                "adhoc" when sql.ValueKind == JsonValueKind.String &&
                    sql.GetString() == originalSql.GetString() &&
                    DecisionFollowUpPolicy.HasText(sql.GetString(), 2048) => new(kind, sql.GetString(), proposedChart),
                "clarification" when sql.ValueKind == JsonValueKind.Null => new(kind, null),
                _ => null
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Optional presentation metadata is not an authority for the query or its values.
    private static ChartIntent? ReadMatchingChart(JsonElement candidate, JsonElement generated)
    {
        if (!candidate.TryGetProperty("chart_intent", out var supplied) ||
            !generated.TryGetProperty("chart_intent", out var original) ||
            supplied.ValueKind != JsonValueKind.Object || original.ValueKind != JsonValueKind.Object ||
            !Unique(supplied) || !Unique(original) || !JsonElement.DeepEquals(supplied, original))
        {
            return null;
        }

        try
        {
            var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
            var intent = supplied.Deserialize<ChartIntent>(options);
            var expected = original.Deserialize<ChartIntent>(options);
            return intent is not null && intent == expected && InteractiveQuestionService.ValidChartIntent(intent)
                ? intent : null;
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
