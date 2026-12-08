using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed class SubmissionSchemas(string dataDirectory)
{
    private readonly Lazy<JsonSchema> _brief = new(() => Load(dataDirectory, "brief_schema.json"));
    private readonly Lazy<JsonSchema> _answer = new(() => Load(dataDirectory, "qa_answer_schema.json"));

    internal bool IsValid(string file, JsonElement value)
    {
        var schema = file switch
        {
            "brief_schema.json" => _brief.Value,
            "qa_answer_schema.json" => _answer.Value,
            _ => throw new ArgumentException("Unknown submission schema.", nameof(file))
        };
        return ReportMessageSchema.HasUniqueMembers(value) &&
            schema.Evaluate(value, new EvaluationOptions { RequireFormatValidation = true }).IsValid;
    }

    internal JsonObject ReadWireSchema(string file) => file is "brief_schema.json" or "qa_answer_schema.json"
        ? ReadSchemaDocument(dataDirectory, file)
        : throw new ArgumentException("Unknown submission schema.", nameof(file));

    private static JsonSchema Load(string dataDirectory, string file) =>
        JsonSerializer.Deserialize<JsonSchema>(ReadSchemaDocument(dataDirectory, file))
            ?? throw new InvalidDataException("Invalid submission schema.");

    private static JsonObject ReadSchemaDocument(string dataDirectory, string file)
    {
        using var stream = File.OpenRead(Path.Combine(dataDirectory, "output_contract", file));
        var document = JsonNode.Parse(stream)?.AsObject() ?? throw new InvalidDataException("Invalid submission schema.");
        CloseDeclaredObjects(document);
        return document;
    }

    // The evaluation schemas allow additional members by default. Product export admits only their declared fields
    // on defined records, while preserving explicitly open payloads such as QA rows and the decision card object.
    private static void CloseDeclaredObjects(JsonObject schema)
    {
        if (schema["properties"] is JsonObject properties)
        {
            schema.TryAdd("additionalProperties", JsonValue.Create(false));
            foreach (var property in properties.Select(entry => entry.Value).OfType<JsonObject>())
            {
                CloseDeclaredObjects(property);
            }
        }

        if (schema["items"] is JsonObject items)
        {
            CloseDeclaredObjects(items);
        }

        if (schema["$defs"] is JsonObject definitions)
        {
            foreach (var definition in definitions.Select(entry => entry.Value).OfType<JsonObject>())
            {
                CloseDeclaredObjects(definition);
            }
        }
    }
}
