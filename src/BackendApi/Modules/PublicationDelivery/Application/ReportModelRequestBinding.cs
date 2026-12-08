using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// Shared by generation and semantic review; bind the exact provider request
// against the persisted call and the Backend-built authorized projection.
internal static class ReportModelRequestBinding
{
    internal static string LoadPrompt(string name)
    {
        using var stream = typeof(ReportModelRequestBinding).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("The shared report prompt is missing.");
        using var reader = new StreamReader(stream);
        // Match Python's universal newline handling before binding the exact provider request.
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').TrimEnd('\n');
    }

    internal static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal static string? Verify(string requestJson, string requestHash, string model, int outputBound,
        string prompt, string inputType, string expectedInput) =>
        VerifyEnvelope(requestJson, requestHash, model, outputBound, prompt, inputType, expectedInput);

    internal static bool VerifyExactInput(string requestJson, string requestHash, string model, int outputBound,
        string prompt, string expectedInput) =>
        VerifyEnvelope(requestJson, requestHash, model, outputBound, prompt, null, expectedInput) is not null;

    private static string? VerifyEnvelope(string requestJson, string requestHash, string model, int outputBound,
        string prompt, string? inputType, string expectedInput)
    {
        if (Hash(requestJson) != requestHash ||
            inputType is not null && !ReportMessageSchema.IsValid(inputType, expectedInput))
        {
            return null;
        }

        try
        {
            using var request = JsonDocument.Parse(requestJson);
            var body = request.RootElement;
            if (!HasMembers(body, ["model", "temperature", "max_tokens", "stream", "messages"])
                || body.GetProperty("model").GetString() != model
                || body.GetProperty("temperature").GetDecimal() != 0
                || body.GetProperty("max_tokens").GetInt32() != outputBound
                || body.GetProperty("stream").GetBoolean()
                || body.GetProperty("messages").ValueKind != JsonValueKind.Array
                || body.GetProperty("messages").GetArrayLength() != 2)
            {
                return null;
            }

            var system = body.GetProperty("messages")[0];
            var user = body.GetProperty("messages")[1];
            if (!HasMembers(system, ["role", "content"]) || !HasMembers(user, ["role", "content"])
                || system.GetProperty("role").GetString() != "system"
                || system.GetProperty("content").GetString() != prompt
                || user.GetProperty("role").GetString() != "user"
                || user.GetProperty("content").GetString() is not { } actualInput
                || inputType is not null && !ReportMessageSchema.IsValid(inputType, actualInput))
            {
                return null;
            }

            if (inputType is null)
            {
                return actualInput == expectedInput ? Hash(actualInput) : null;
            }

            using var expected = JsonDocument.Parse(expectedInput);
            using var actual = JsonDocument.Parse(actualInput);
            return JsonElement.DeepEquals(expected.RootElement, actual.RootElement) ? Hash(actualInput) : null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static bool HasMembers(JsonElement value, string[] required)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var names = value.EnumerateObject().Select(property => property.Name).ToArray();
        return names.Length == required.Length && required.All(name => names.Contains(name, StringComparer.Ordinal));
    }
}
