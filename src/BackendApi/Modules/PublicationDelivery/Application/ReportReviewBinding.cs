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
    private static readonly Lazy<string> Prompt = new(() => ReportModelRequestBinding.LoadPrompt("semantic-review-v1.txt"));

    internal static BoundReview? Verify(StoredReviewBinding binding, string reauthorizedInput,
        string actualRequestJson, string? modelInputJson = null)
    {
        var inputType = binding.JobType switch
        {
            "AnalyzeSignal" => "AnalysisInput",
            "WriteManagerReport" => "WriterInput",
            _ => null
        };
        var outputType = binding.JobType == "AnalyzeSignal" ? "AnalysisOutput" : "WriterOutput";
        if (inputType is null || (binding.JobType != "AnalyzeSignal" && modelInputJson is not null)
            || !ReportMessageSchema.IsValid(inputType, reauthorizedInput)
            || !ReportMessageSchema.IsValid(inputType, binding.InputJson)
            || !ReportMessageSchema.IsValid(outputType, binding.CandidatePayload)
            || !ReportMessageSchema.IsValid("SemanticReviewOutput", binding.ReviewPayload)
            || !ReportMessageSchema.IsValid("SemanticReviewOutput", binding.Completion)
            || ReportModelRequestBinding.Hash(binding.CandidatePayload) != binding.CandidateHash
            || ReportModelRequestBinding.Hash(binding.ReviewPayload) != binding.ReviewHash
            || ReportModelRequestBinding.Hash(actualRequestJson) != binding.RequestHash)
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
                ? ReportSemanticReviewBuilder.ForAnalysis(binding.CandidateRef, binding.InputJson, binding.CandidatePayload,
                    modelInputJson)
                : ReportSemanticReviewBuilder.ForWriter(binding.CandidateRef, binding.InputJson, binding.CandidatePayload);
            if (projection is null)
            {
                return null;
            }

            var inputHash = ReportModelRequestBinding.Verify(actualRequestJson, binding.RequestHash,
                binding.Model, binding.OutputBound, Prompt.Value, "SemanticReviewInput", projection);
            if (inputHash is null || ReportLocalRules.CheckReview(projection, binding.Completion).Count != 0)
            {
                return null;
            }

            return new(review.RootElement.GetProperty("verdict").GetString()!,
                review.RootElement.GetProperty("findings").GetRawText(), inputHash);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

}
