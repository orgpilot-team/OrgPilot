using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record StoredReviewBinding(string JobType, string InputContextRef, string InputJson,
    string CandidateRef, string CandidateHash, string CandidatePayload, int Revision,
    string ReviewRef, string ReviewHash, string ReviewPayload, Guid CallId,
    string RequestHash, string Model, int OutputBound, string Completion);

internal sealed record BoundReview(string Verdict, string FindingsJson, string InputHash);

// This is a receipt/provenance check, not an acceptance decision. The caller must
// have reauthorized the full context and passed every deterministic report gate.
internal static class ReportReviewBinding
{
    private static readonly Lazy<string> Prompt = new(() =>
    {
        using var stream = typeof(ReportReviewBinding).Assembly.GetManifestResourceStream("semantic-review-v1.txt")
            ?? throw new InvalidOperationException("The shared review prompt is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd('\n');
    });

    internal static BoundReview? Verify(StoredReviewBinding binding, string reauthorizedInput,
        string actualRequestJson)
    {
        var inputType = binding.JobType switch
        {
            "AnalyzeSignal" => "AnalysisInput",
            "WriteManagerReport" => "WriterInput",
            _ => null
        };
        var outputType = binding.JobType == "AnalyzeSignal" ? "AnalysisOutput" : "WriterOutput";
        if (inputType is null || !ReportMessageSchema.IsValid(inputType, reauthorizedInput)
            || !ReportMessageSchema.IsValid(inputType, binding.InputJson)
            || !ReportMessageSchema.IsValid(outputType, binding.CandidatePayload)
            || !ReportMessageSchema.IsValid("SemanticReviewOutput", binding.ReviewPayload)
            || !ReportMessageSchema.IsValid("SemanticReviewOutput", binding.Completion)
            || Hash(binding.CandidatePayload) != binding.CandidateHash
            || Hash(binding.ReviewPayload) != binding.ReviewHash
            || Hash(actualRequestJson) != binding.RequestHash)
        {
            return null;
        }

        try
        {
            using var input = JsonDocument.Parse(reauthorizedInput);
            using var storedInput = JsonDocument.Parse(binding.InputJson);
            using var review = JsonDocument.Parse(binding.ReviewPayload);
            using var completion = JsonDocument.Parse(binding.Completion);
            if (!JsonElement.DeepEquals(input.RootElement, storedInput.RootElement)
                || !JsonElement.DeepEquals(review.RootElement, completion.RootElement))
            {
                return null;
            }

            var projection = binding.JobType == "AnalyzeSignal"
                ? ReportSemanticReviewBuilder.ForAnalysis(binding.CandidateRef, binding.InputJson, binding.CandidatePayload)
                : ReportSemanticReviewBuilder.ForWriter(binding.CandidateRef, binding.InputJson, binding.CandidatePayload);
            if (projection is null)
            {
                return null;
            }

            using var request = JsonDocument.Parse(actualRequestJson);
            var body = request.RootElement;
            if (!HasMembers(body, ["model", "temperature", "max_tokens", "stream", "messages"])
                || body.GetProperty("model").GetString() != binding.Model
                || body.GetProperty("temperature").GetDecimal() != 0
                || body.GetProperty("max_tokens").GetInt32() != binding.OutputBound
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
                || system.GetProperty("content").GetString() != Prompt.Value
                || user.GetProperty("role").GetString() != "user"
                || user.GetProperty("content").GetString() is not { } actualInput
                || !ReportMessageSchema.IsValid("SemanticReviewInput", actualInput))
            {
                return null;
            }

            using var expected = JsonDocument.Parse(projection);
            using var actual = JsonDocument.Parse(actualInput);
            if (!JsonElement.DeepEquals(expected.RootElement, actual.RootElement)
                || ReportLocalRules.CheckReview(projection, binding.Completion).Count != 0)
            {
                return null;
            }

            return new(review.RootElement.GetProperty("verdict").GetString()!,
                review.RootElement.GetProperty("findings").GetRawText(), Hash(actualInput));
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

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
