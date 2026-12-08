using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// Only trusted rule codes and field paths are returned to the model. Never
// replay the rejected candidate or reviewer-authored prose as instructions.
internal static class ReportCorrectionPrompt
{
    internal static string? ForAnalysis(IReadOnlyList<ReportRuleIssue> issues, BoundReview? review,
        string? reviewInput, bool supplementary = false) =>
        Build(ReportGenerationBinding.AnalysisPrompt(supplementary), issues, review, reviewInput);

    internal static string? ForWriter(IReadOnlyList<ReportRuleIssue> issues, BoundReview? review, string? reviewInput) =>
        Build(ReportGenerationBinding.ReportWritingPrompt, issues, review, reviewInput);

    private static string? Build(string originalPrompt, IReadOnlyList<ReportRuleIssue> issues,
        BoundReview? review, string? reviewInput)
    {
        if (issues.Any(i => i.HardRejection))
        {
            return null;
        }

        object[] feedback;
        if (review is null)
        {
            if (issues.Count == 0) return null;
            feedback = issues.Take(32).Select(i => (object)new
            {
                rule_id = i.RuleId, field_path = i.FieldPath, reason = i.Code
            }).ToArray();
        }
        else
        {
            if (review.Verdict != "needs_correction" || reviewInput is null) return null;
            using var projection = JsonDocument.Parse(reviewInput);
            using var findings = JsonDocument.Parse(review.FindingsJson);
            var claims = projection.RootElement.GetProperty("claims").EnumerateArray()
                .ToDictionary(c => c.GetProperty("claim_ref").GetString()!, StringComparer.Ordinal);
            var rules = projection.RootElement.GetProperty("validation_rules").EnumerateArray()
                .ToDictionary(r => r.GetProperty("rule_id").GetString()!, StringComparer.Ordinal);
            feedback = findings.RootElement.EnumerateArray().Take(32).Select(f =>
            {
                var rule = f.GetProperty("rule_id").GetString()!;
                return (object)new
                {
                    rule_id = rule,
                    field_path = claims[f.GetProperty("claim_ref").GetString()!].GetProperty("field_path").GetString(),
                    reason = rules[rule].GetProperty("rubric").GetString()
                };
            }).ToArray();
            if (feedback.Length == 0) return null;
        }

        return originalPrompt
            + "\n\nOne correction is permitted. Regenerate the complete output using only the same authorized input."
            + " Address these Backend-verified rule violations. All original rules still apply. "
            + "Remove unsupported claims rather than adding facts. Feedback: " + JsonSerializer.Serialize(feedback);
    }
}
