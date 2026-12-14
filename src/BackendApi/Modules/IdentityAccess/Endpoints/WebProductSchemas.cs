using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.ChartPresentation.Validation;
using Microsoft.OpenApi;
using OrgPilot.ChartPresentation.Contracts;

namespace OrgPilot.BackendApi.Modules.IdentityAccess;

internal static class WebProductSchemas
{
    // The serializer writes decimal chart values as strings. ASP.NET's default schema
    // also describes its tolerant input reader (number|string); narrow the response
    // properties to the exact lossless representation. These types are response-only.
    internal static Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var type = context.JsonTypeInfo.Type;
        if (type == typeof(WorkflowStateResponse))
        {
            SetProperty(schema, "controlRoom", new OpenApiSchema { Type = JsonSchemaType.Object | JsonSchemaType.Null });
            schema.Required?.Remove("controlRoom");
        }
        if (type == typeof(ChartPoint) || type == typeof(ChartTargetSpec))
        {
            if (schema.Properties is null || !schema.Properties.ContainsKey("value"))
            {
                throw new InvalidOperationException("Chart value schema is missing.");
            }
            schema.Properties["value"] = new OpenApiSchema
            {
                Type = type == typeof(ChartPoint)
                    ? JsonSchemaType.String | JsonSchemaType.Null
                    : JsonSchemaType.String,
                Pattern = @"^-?(?:0|[1-9]\d*)(?:\.\d+)?$"
            };
        }
        if (type == typeof(ThresholdPreviewCommand) || type == typeof(ThresholdPreviewView))
        {
            SetProperty(schema, "target", NullableExactDecimal());
            SetProperty(schema, "warn", NullableExactDecimal());
            if (type == typeof(ThresholdPreviewView))
            {
                SetProperty(schema, "previousTarget", NullableExactDecimal());
                SetProperty(schema, "previousWarn", NullableExactDecimal());
                SetProperty(schema, "crit", NullableExactDecimal());
            }
        }
        if (type == typeof(ManagedKpiPreviewCommand) || type == typeof(ManagedKpiPreviewView) ||
            type == typeof(ManagementKpiItem))
        {
            SetProperty(schema, "target", NullableExactDecimal());
            SetProperty(schema, "warn", NullableExactDecimal());
            SetProperty(schema, "crit", NullableExactDecimal());
        }
        if (type == typeof(NativeCatalogEntry))
        {
            SetProperty(schema, "target", NullableExactDecimal());
            SetProperty(schema, "warn", NullableExactDecimal());
            SetProperty(schema, "crit", NullableExactDecimal());
        }
        if (type == typeof(NativePreviewPoint))
        {
            SetProperty(schema, "value", NullableExactDecimal());
        }
        if (type == typeof(SharedVisualizationSetting) || type == typeof(VisualizationPreviewView) ||
            type == typeof(VisualizationPreviewCommand))
        {
            SetProperty(schema, "chartType", StringEnum("line", "bar"));
        }
        if (type == typeof(DashboardPeriodComparison))
        {
            SetProperty(schema, "outcome", StringEnum("available", "data_unavailable", "incomplete", "non_comparable"));
            SetProperty(schema, "difference", NullableExactDecimal());
        }
        if (type == typeof(DashboardPeriodWindow))
        {
            SetProperty(schema, "value", NullableExactDecimal());
        }
        if (type == typeof(DashboardChartPresentation))
        {
            SetProperty(schema, "interpolation", StringEnum("linear", "monotone", "step"));
            SetProperty(schema, "fill", StringEnum("none", "area"));
        }
        if (type == typeof(DashboardChartReference))
        {
            SetProperty(schema, "kind", StringEnum("target", "warning", "critical", "baseline"));
            SetProperty(schema, "value", ExactDecimal());
        }
        if (type == typeof(DashboardSalesTarget))
        {
            SetProperty(schema, "outcome", StringEnum("available", "data_unavailable"));
            SetProperty(schema, "netRevenueMillionToman", NullableExactDecimal());
            SetProperty(schema, "proportionalTargetAttainmentPct", NullableExactDecimal());
        }
        if (type == typeof(ChartSpec))
        {
            SetProperty(schema, "schemaVersion", StringEnum(ChartSpecValidator.SchemaVersion));
            SetProperty(schema, "type", StringEnum("line", "bar", "grouped_bar", "stacked_bar", "donut"));
        }
        if (type == typeof(PresentationResponse<JsonElement>))
        {
            var formal = context.ApplicationServices.GetRequiredService<SubmissionSchemas>();
            SetProperty(schema, "schemaVersion", StringEnum(ChartSpecValidator.SchemaVersion));
            SetProperty(schema, "contentType", StringEnum("report", "answer"));
            // Currently only validated report and answer content use this concrete HTTP type.
            SetProperty(schema, "status", StringEnum("available"));
            SetProperty(schema, "content", new OpenApiSchema
            {
                OneOf = [FormalSchema(formal, "brief_schema.json", "FormalBriefContent"),
                    FormalSchema(formal, "qa_answer_schema.json", "FormalAnswerContent")]
            });
        }
        if (type == typeof(QuestionStatusView))
        {
            var formal = context.ApplicationServices.GetRequiredService<SubmissionSchemas>();
            SetProperty(schema, "answer", new OpenApiSchema
            {
                OneOf = [new OpenApiSchema { Type = JsonSchemaType.Null },
                    FormalSchema(formal, "qa_answer_schema.json", "FormalAnswerContent")]
            });
        }
        return Task.CompletedTask;
    }

    private static OpenApiSchema NullableExactDecimal() => ExactDecimal(nullable: true);

    private static OpenApiSchema ExactDecimal(bool nullable = false) => new()
    {
        Type = nullable ? JsonSchemaType.String | JsonSchemaType.Null : JsonSchemaType.String,
        Pattern = @"^-?(?:0|[1-9]\d*)(?:\.\d+)?$"
    };

    private static OpenApiSchema StringEnum(params string[] values) => new()
    {
        Type = JsonSchemaType.String,
        Enum = values.Select(value => (JsonNode)JsonValue.Create(value)!).ToList()
    };

    private static void SetProperty(OpenApiSchema schema, string name, OpenApiSchema value)
    {
        if (schema.Properties is null || !schema.Properties.ContainsKey(name))
        {
            throw new InvalidOperationException($"Expected product response property '{name}'.");
        }
        schema.Properties[name] = value;
    }

    // The existing SubmissionSchemas loader is also the authority for the nested formal
    // payload. Do not maintain a second handwritten copy or loosen its closed records.
    // Translate only the supported subset; unexpected schema features must fail generation.
    private static OpenApiSchema FormalSchema(SubmissionSchemas schemas, string file, string title)
    {
        var source = schemas.ReadWireSchema(file);
        var schema = Translate(source, source, 0);
        schema.Title = title;
        return schema;
    }

    private static readonly HashSet<string> SupportedKeywords = new(StringComparer.Ordinal)
    {
        "$schema", "$defs", "$ref", "title", "description", "type", "properties", "required",
        "items", "additionalProperties", "enum", "format", "minimum", "maximum", "maxItems"
    };

    private static OpenApiSchema Translate(JsonObject node, JsonObject root, int depth)
    {
        if (depth > 32 || node.Any(pair => !SupportedKeywords.Contains(pair.Key)))
        {
            throw new InvalidDataException("Unsupported formal schema keyword or depth.");
        }
        if (node["$ref"] is JsonValue reference)
        {
            var path = reference.GetValue<string>();
            const string prefix = "#/$defs/";
            if (node.Count != 1 || !path.StartsWith(prefix, StringComparison.Ordinal) ||
                root["$defs"] is not JsonObject definitions ||
                definitions[path[prefix.Length..]] is not JsonObject target)
            {
                throw new InvalidDataException("Unsupported formal schema reference.");
            }
            return Translate(target, root, depth + 1);
        }

        JsonSchemaType? type = node["type"] switch
        {
            null => null,
            JsonValue value => ReadType(value.GetValue<string>()),
            JsonArray values => values.Aggregate((JsonSchemaType)0,
                (flags, value) => flags | ReadType(value!.GetValue<string>())),
            _ => throw new InvalidDataException("Invalid formal schema type.")
        };
        var result = new OpenApiSchema
        {
            Type = type,
            Title = node["title"]?.GetValue<string>(),
            Description = node["description"]?.GetValue<string>(),
            Format = node["format"]?.GetValue<string>(),
            Minimum = node["minimum"]?.ToJsonString(),
            Maximum = node["maximum"]?.ToJsonString(),
            MaxItems = node["maxItems"]?.GetValue<int>()
        };
        if (node["properties"] is JsonObject properties)
        {
            result.Properties = properties.ToDictionary(pair => pair.Key,
                pair => (IOpenApiSchema)Translate(pair.Value!.AsObject(), root, depth + 1), StringComparer.Ordinal);
        }
        if (node["required"] is JsonArray required)
        {
            result.Required = required.Select(value => value!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        }
        if (node["items"] is JsonObject items)
        {
            result.Items = Translate(items, root, depth + 1);
        }
        if (node["additionalProperties"] is JsonValue additional)
        {
            result.AdditionalPropertiesAllowed = additional.GetValue<bool>();
        }
        if (node["enum"] is JsonArray allowed)
        {
            result.Enum = allowed.Select(value => value!.DeepClone()).ToList();
        }
        return result;
    }

    private static JsonSchemaType ReadType(string type) => type switch
    {
        "object" => JsonSchemaType.Object,
        "array" => JsonSchemaType.Array,
        "string" => JsonSchemaType.String,
        "integer" => JsonSchemaType.Integer,
        "number" => JsonSchemaType.Number,
        "boolean" => JsonSchemaType.Boolean,
        "null" => JsonSchemaType.Null,
        _ => throw new InvalidDataException("Unsupported formal schema type.")
    };
}
