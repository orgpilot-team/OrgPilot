using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace OrgPilot.Acceptance;

/// <summary>Independent JsonSchema.Net conformance check against the committed generated
/// document, using actual authorized application results and ASP.NET Web serializer defaults.</summary>
internal static class OpenApiWireChecks
{
    private const string Variable = "WEB_API_CONTRACT_PATH";
    private static readonly JsonSerializerOptions WireOptions = new(JsonSerializerDefaults.Web);
    private static readonly Lazy<JsonObject> Definitions = new(LoadDefinitions);
    internal static bool Enabled => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable));

    internal static bool Matches<T>(string schemaName, T? value)
    {
        if (value is null || !Definitions.Value.ContainsKey(schemaName))
        {
            return false;
        }
        // Rebase only local component references to the JSON Schema dialect's $defs.
        // The schemas themselves are the exact emitted constraints, not copies of DTO logic.
        var root = new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["$defs"] = Definitions.Value.DeepClone(),
            ["$ref"] = "#/$defs/" + schemaName
        };
        var schema = JsonSerializer.Deserialize<JsonSchema>(root)
            ?? throw new InvalidDataException("Invalid published product response schema.");
        var wire = JsonSerializer.SerializeToElement(value, WireOptions);
        return schema.Evaluate(wire, new EvaluationOptions { RequireFormatValidation = true }).IsValid;
    }

    private static JsonObject LoadDefinitions()
    {
        var path = Environment.GetEnvironmentVariable(Variable)
            ?? throw new InvalidOperationException("The CI product contract path was not configured.");
        using var stream = File.OpenRead(path);
        var document = JsonNode.Parse(stream)?.AsObject()
            ?? throw new InvalidDataException("Missing published OpenAPI document.");
        if (document["openapi"]?.GetValue<string>().StartsWith("3.1.", StringComparison.Ordinal) != true ||
            document["components"]?["schemas"] is not JsonObject schemas)
        {
            throw new InvalidDataException("Expected a versioned OpenAPI 3.1 component document.");
        }
        var definitions = schemas.DeepClone().AsObject();
        RewriteReferences(definitions);
        return definitions;
    }

    private static void RewriteReferences(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            if (obj["$ref"] is JsonValue value)
            {
                var reference = value.GetValue<string>();
                const string prefix = "#/components/schemas/";
                if (!reference.StartsWith(prefix, StringComparison.Ordinal))
                {
                    throw new InvalidDataException("Unexpected external or unsupported schema reference.");
                }
                obj["$ref"] = "#/$defs/" + reference[prefix.Length..];
            }
            foreach (var child in obj.ToArray())
            {
                RewriteReferences(child.Value);
            }
        }
        else if (node is JsonArray array)
        {
            foreach (var child in array)
            {
                RewriteReferences(child);
            }
        }
    }
}
