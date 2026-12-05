using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record StoredGenerationBinding(string JobType, string InputContextRef, string InputJson,
    string ContextHash, string ProvenanceJson, string CandidateRef, string CandidateHash, string CandidatePayload,
    Guid CallId, string RequestHash, string Model, int OutputBound, string Completion,
    string? CorrectionPrompt = null, int Revision = 1, string? CorrectionReceipt = null);

internal sealed record BoundGeneration(string InputHash, IReadOnlyList<ReportRuleIssue> Issues);

internal static class ReportGenerationBinding
{
    private static readonly Lazy<string> AnalyzerPrompt = new(() => ReportModelRequestBinding.LoadPrompt("analyzer-v1.txt"));
    private static readonly Lazy<string> AnalyzerEvidencePrompt = new(() =>
        AnalyzerPrompt.Value + "\n\n" + ReportModelRequestBinding.LoadPrompt("analyzer-evidence-v1.txt"));
    internal static string AnalysisPrompt(bool supplementary) =>
        supplementary ? AnalyzerEvidencePrompt.Value : AnalyzerPrompt.Value;

    private static readonly Lazy<string> WriterPrompt = new(() => ReportModelRequestBinding.LoadPrompt("writer-v1.txt"));
    internal static string ReportWritingPrompt => WriterPrompt.Value;

    // This first generation gate does not grant acceptance. The calling service
    // must reauthorize the context and perform authoritative decision checks.
    internal static BoundGeneration? Verify(StoredGenerationBinding binding, string reauthorizedInput,
        string reauthorizedContextHash, string actualRequestJson, string? modelInputJson = null)
    {
        var analyzer = binding.JobType == "AnalyzeSignal";
        if ((!analyzer && binding.JobType != "WriteManagerReport") || (!analyzer && modelInputJson is not null))
        {
            return null;
        }

        var inputType = analyzer ? "AnalysisInput" : "WriterInput";
        var outputType = analyzer ? "AnalysisOutput" : "WriterOutput";
        if (binding.ContextHash != reauthorizedContextHash ||
            !ReportMessageSchema.IsValid(inputType, binding.InputJson) ||
            !ReportMessageSchema.IsValid(inputType, reauthorizedInput) ||
            ReportModelRequestBinding.Hash(binding.CandidatePayload) != binding.CandidateHash)
        {
            return null;
        }

        try
        {
            using var input = JsonDocument.Parse(reauthorizedInput);
            using var stored = JsonDocument.Parse(binding.InputJson);
            using var candidate = JsonDocument.Parse(binding.CandidatePayload);
            using var completion = JsonDocument.Parse(binding.Completion);
            if (candidate.RootElement.ValueKind != JsonValueKind.Object || completion.RootElement.ValueKind != JsonValueKind.Object
                || !ReportMessageSchema.HasUniqueMembers(candidate.RootElement)
                || !ReportMessageSchema.HasUniqueMembers(completion.RootElement)
                || !JsonElement.DeepEquals(input.RootElement, stored.RootElement) ||
                !JsonElement.DeepEquals(candidate.RootElement, completion.RootElement))
            {
                return null;
            }

            if (modelInputJson is not null)
            {
                if (!ReportMessageSchema.IsValid("AnalyzerModelInput", modelInputJson))
                {
                    return null;
                }

                using var modelInput = JsonDocument.Parse(modelInputJson);
                if (!JsonElement.DeepEquals(modelInput.RootElement.GetProperty("analysis_input"), stored.RootElement))
                {
                    return null;
                }
            }

            var inputHash = ReportModelRequestBinding.Verify(actualRequestJson, binding.RequestHash,
                binding.Model, binding.OutputBound, binding.CorrectionPrompt ??
                    (analyzer ? AnalysisPrompt(modelInputJson is not null) : WriterPrompt.Value),
                modelInputJson is null ? inputType : "AnalyzerModelInput", modelInputJson ?? binding.InputJson);
            if (inputHash is null)
            {
                return null;
            }

            if (!ReportMessageSchema.IsValid(outputType, binding.CandidatePayload) ||
                !ReportMessageSchema.IsValid(outputType, binding.Completion))
            {
                return new(inputHash, [new("DV-01", "/", "invalid-candidate-schema")]);
            }

            if (!analyzer)
            {
                return new(inputHash, ReportLocalRules.CheckWriter(binding.InputJson, binding.CandidatePayload));
            }

            using var provenance = JsonDocument.Parse(binding.ProvenanceJson);
            var identities = provenance.RootElement.GetProperty("witness_identities").EnumerateObject()
                .ToDictionary(entry => entry.Name,
                    entry => (IReadOnlySet<string>)entry.Value.EnumerateArray().Select(value => value.GetString()!)
                        .ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
            return new(inputHash, ReportLocalRules.CheckAnalysis(binding.InputJson, binding.CandidatePayload,
                identities, new AnalysisBounds()));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException
            or KeyNotFoundException or ArgumentException)
        {
            return null;
        }
    }
}
