using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// The same Draft 2020-12 definitions are consumed by Python. Schema success is not domain acceptance.
internal static class ReportMessageSchema
{
    private static readonly string[] MessageTypes =
    [
        "AnalysisInput", "AnalysisOutput", "WriterInput", "WriterOutput",
        "SemanticReviewInput", "SemanticReviewOutput",
        "SupplementaryEvidenceRequest", "SupplementaryEvidenceResult", "AnalyzerModelInput"
    ];

    private static readonly Lazy<IReadOnlyDictionary<string, JsonSchema>> Schemas = new(Load);

    internal static bool IsValid(string messageType, string payload)
    {
        if (!Schemas.Value.TryGetValue(messageType, out var schema))
        {
            throw new ArgumentException("Unsupported report message type.", nameof(messageType));
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            if (!HasUniqueMembers(document.RootElement))
            {
                return false;
            }

            return schema.Evaluate(document.RootElement,
                new EvaluationOptions { RequireFormatValidation = true }).IsValid;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static IReadOnlyDictionary<string, JsonSchema> Load()
    {
        using var stream = typeof(ReportMessageSchema).Assembly.GetManifestResourceStream("agent-report-v1.schema.json")
            ?? throw new InvalidOperationException("The shared report schema is missing.");
        var bundle = JsonNode.Parse(stream)?.AsObject()
            ?? throw new InvalidDataException("The report schema bundle is invalid.");
        return MessageTypes.ToDictionary(type => type, type =>
        {
            var root = bundle.DeepClone().AsObject();
            root["$ref"] = "#/$defs/" + type;
            return JsonSerializer.Deserialize<JsonSchema>(root.ToJsonString())
                ?? throw new InvalidDataException("The report schema definition is invalid.");
        }, StringComparer.Ordinal);
    }

    internal static bool HasUniqueMembers(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            return value.EnumerateObject().All(property => names.Add(property.Name) && HasUniqueMembers(property.Value));
        }

        return value.ValueKind != JsonValueKind.Array || value.EnumerateArray().All(HasUniqueMembers);
    }
}
