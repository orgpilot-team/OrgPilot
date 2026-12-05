using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record ReportRuleIssue(string RuleId, string FieldPath, string Code, bool HardRejection = false);

internal sealed record AnalysisBounds(int ProbableCauses = 5, int AlternativeCauses = 5,
    int DecisionOptions = 3, int CauseCharacters = 1000);

// Local deterministic gates. These never grant access or establish semantic support.
// The Output Validator must additionally reauthorize the actual full context and
// recheck authoritative query values, pinned versions, and decision proposal compatibility.
internal static class ReportLocalRules
{
    private static readonly Regex NumberReference = new(@"\{\{number:([A-Za-z0-9_-]+)\}\}",
        RegexOptions.CultureInvariant);
    private static readonly Regex LiteralDigit = new(@"\p{Nd}", RegexOptions.CultureInvariant);

    internal static string RenderNumbers(string prose, Func<string, string> resolve) =>
        NumberReference.Replace(prose, match => resolve(match.Groups[1].Value));

    internal static IEnumerable<string> ReferencedNumbers(string prose) =>
        NumberReference.Matches(prose).Select(match => match.Groups[1].Value);

    internal static IReadOnlyList<ReportRuleIssue> CheckAnalysis(string inputJson, string outputJson,
        IReadOnlyDictionary<string, IReadOnlySet<string>> witnessIdentities, AnalysisBounds bounds)
    {
        if (!ReportMessageSchema.IsValid("AnalysisInput", inputJson))
        {
            return [new("DV-01", "/", "invalid-trusted-input", true)];
        }

        if (!ReportMessageSchema.IsValid("AnalysisOutput", outputJson))
        {
            return [new("DV-01", "/", "invalid-candidate-schema")];
        }

        if (bounds.ProbableCauses <= 0 || bounds.AlternativeCauses <= 0
            || bounds.DecisionOptions <= 0 || bounds.CauseCharacters <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds));
        }

        using var input = JsonDocument.Parse(inputJson);
        using var output = JsonDocument.Parse(outputJson);
        var issues = new List<ReportRuleIssue>();
        var evidence = Unique(input.RootElement.GetProperty("evidence"), "id", "/evidence", issues);
        var numbers = evidence.Where(entry => Text(entry.Value, "kind") == "metric")
            .Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);

        foreach (var (key, record) in evidence)
        {
            var path = "/evidence/" + key;
            if (!witnessIdentities.TryGetValue(key, out var identities) || identities.Count == 0)
            {
                issues.Add(new("DV-04", path, "missing-trusted-provenance", true));
            }

            var end = Text(record, "period_end");
            if (end is not null && string.CompareOrdinal(end, Text(record, "period_start")) < 0)
            {
                issues.Add(new("DV-05", path, "invalid-evidence-period", true));
            }

            if (record.GetProperty("payload").TryGetProperty("metric_refs", out var metrics))
            {
                CheckRefs(metrics, numbers, path + "/payload/metric_refs", issues);
            }
        }

        if (witnessIdentities.Keys.Any(key => !evidence.ContainsKey(key)))
        {
            issues.Add(new("DV-04", "/evidence", "unbound-provenance", true));
        }

        var signal = input.RootElement.GetProperty("signal");
        var observed = evidence.Where(entry => Text(entry.Value, "kind") is "metric" or "workflow")
            .Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
        CheckRef(Text(signal, "value_ref"), observed, "/signal/value_ref", issues);
        foreach (var field in new[] { "baseline_ref", "deviation_ref" })
        {
            CheckRef(Text(signal, field), numbers, "/signal/" + field, issues);
        }

        var definition = input.RootElement.GetProperty("kpi_definition");
        if (definition.ValueKind != JsonValueKind.Null)
        {
            foreach (var field in new[] { "target_ref", "warn_ref", "crit_ref" })
            {
                CheckRef(Text(definition, field), numbers, "/kpi_definition/" + field, issues);
            }
        }

        var kinds = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["breakdowns"] = ["metric"],
            ["related_events"] = ["event"],
            ["workload_capacity"] = ["metric"],
            ["related_workflows"] = ["workflow"],
            ["signal_history"] = ["signal_history"],
            ["decision_history"] = ["decision", "decision_effect"],
            ["data_issues"] = ["data_issue"]
        };
        foreach (var (field, allowedKinds) in kinds)
        {
            if (input.RootElement.TryGetProperty(field, out var references))
            {
                var allowed = evidence.Where(entry => allowedKinds.Contains(Text(entry.Value, "kind")))
                    .Select(entry => entry.Key).ToHashSet(StringComparer.Ordinal);
                CheckRefs(references, allowed, "/" + field, issues);
            }
        }

        var candidate = output.RootElement;
        var evidenceIds = evidence.Keys.ToHashSet(StringComparer.Ordinal);
        var causes = candidate.GetProperty("probable_causes");
        var alternatives = candidate.GetProperty("alternative_causes");
        var options = candidate.GetProperty("decision_options");
        if (causes.GetArrayLength() > bounds.ProbableCauses
            || alternatives.GetArrayLength() > bounds.AlternativeCauses
            || options.GetArrayLength() > bounds.DecisionOptions)
        {
            issues.Add(new("DV-01", "/", "candidate-cardinality-limit"));
        }

        Unique(causes, "cause_id", "/probable_causes", issues, hard: false);
        Unique(options, "option_id", "/decision_options", issues, hard: false);

        CheckClaim(candidate.GetProperty("summary"), "/summary", evidenceIds, numbers, issues);
        foreach (var field in new[] { "impact", "probable_causes", "alternative_causes", "limitations" })
        {
            var index = 0;
            foreach (var claim in candidate.GetProperty(field).EnumerateArray())
            {
                var path = "/" + field + "/" + index++;
                CheckClaim(claim, path, evidenceIds, numbers, issues);
                if (field is "probable_causes" or "alternative_causes"
                    && Text(claim, "text_fa")!.EnumerateRunes().Count() > bounds.CauseCharacters)
                {
                    issues.Add(new("DV-01", path + "/text_fa", "cause-text-limit"));
                }

                if (field == "probable_causes")
                {
                    var witnesses = claim.GetProperty("evidence_ids").EnumerateArray()
                        .Select(reference => witnessIdentities.GetValueOrDefault(reference.GetString()!))
                        .Where(value => value is { Count: > 0 }).ToArray();
                    var independent = witnesses.SelectMany((left, i) => witnesses.Skip(i + 1)
                        .Select(right => !left!.Overlaps(right!))).Any(value => value);
                    if (!independent)
                    {
                        issues.Add(new("DV-06", path + "/evidence_ids", "insufficient-independent-witnesses"));
                    }
                }
            }
        }

        var optionIndex = 0;
        foreach (var option in options.EnumerateArray())
        {
            var path = "/decision_options/" + optionIndex++;
            CheckRefs(option.GetProperty("evidence_ids"), evidenceIds, path + "/evidence_ids", issues);
            foreach (var field in new[] { "action_fa", "risk_fa", "cost_fa" })
            {
                CheckProse(Text(option, field), numbers, path + "/" + field, issues);
            }

            CheckClaim(option.GetProperty("expected_effect"), path + "/expected_effect", evidenceIds, numbers, issues);
            foreach (var field in new[] { "estimated_effect_ref", "cost_ref" })
            {
                CheckRef(Text(option, field), numbers, path + "/" + field, issues);
            }

            var metric = option.GetProperty("success_metric_proposal");
            if (metric.ValueKind != JsonValueKind.Null)
            {
                CheckRef(Text(metric, "target_value_ref"), numbers, path + "/target_value_ref", issues);
                foreach (var guardrail in metric.GetProperty("guardrails").EnumerateArray())
                {
                    CheckRef(Text(guardrail, "limit_ref"), numbers, path + "/guardrails/limit_ref", issues);
                }
            }
        }

        return issues;
    }

    internal static IReadOnlyList<ReportRuleIssue> CheckWriter(string inputJson, string outputJson)
    {
        if (!ReportMessageSchema.IsValid("WriterInput", inputJson))
        {
            return [new("DV-01", "/", "invalid-trusted-input", true)];
        }

        if (!ReportMessageSchema.IsValid("WriterOutput", outputJson))
        {
            return [new("DV-01", "/", "invalid-candidate-schema")];
        }

        using var input = JsonDocument.Parse(inputJson);
        using var output = JsonDocument.Parse(outputJson);
        var issues = new List<ReportRuleIssue>();
        var context = input.RootElement.GetProperty("report_context");
        var items = Unique(context.GetProperty("items"), "item_id", "/report_context/items", issues);
        var eligible = context.GetProperty("items").EnumerateArray()
            .Where(item => item.GetProperty("narrative_eligible").GetBoolean())
            .Select(item => Text(item, "item_id")!).ToArray();
        var blocks = Unique(input.RootElement.GetProperty("validated_insights"),
            "analysis_block_id", "/validated_insights", issues);
        var numbers = Unique(input.RootElement.GetProperty("approved_numbers"),
            "id", "/approved_numbers", issues).Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var block in blocks.Values)
        {
            CheckRefs(block.GetProperty("related_item_ids"), items.Keys.ToHashSet(StringComparer.Ordinal),
                "/validated_insights/related_item_ids", issues);
        }

        var candidate = output.RootElement;
        var narratives = candidate.GetProperty("item_narratives");
        var actual = narratives.EnumerateArray().Select(item => Text(item, "item_id")!).ToArray();
        if (actual.Any(item => !items.ContainsKey(item)))
        {
            issues.Add(new("DV-03", "/item_narratives", "unknown-report-item", true));
        }

        if (!actual.SequenceEqual(eligible, StringComparer.Ordinal))
        {
            issues.Add(new("DV-10", "/item_narratives", "canonical-narrative-coverage"));
        }

        CheckProse(Text(candidate, "summary_fa"), numbers, "/summary_fa", issues);
        CheckProse(Text(candidate, "health_summary_fa"), numbers, "/health_summary_fa", issues);
        if (Text(candidate, "health_summary_fa") is not null
            && context.GetProperty("health_summary").ValueKind == JsonValueKind.Null)
        {
            issues.Add(new("DV-10", "/health_summary_fa", "unknown-health-summary"));
        }

        var index = 0;
        foreach (var narrative in narratives.EnumerateArray())
        {
            var path = "/item_narratives/" + index++;
            var itemId = Text(narrative, "item_id")!;
            foreach (var field in new[] { "title_fa", "narrative_fa", "suggested_question_fa" })
            {
                CheckProse(Text(narrative, field), numbers, path + "/" + field, issues);
            }

            var associated = blocks.Where(block => block.Value.GetProperty("related_item_ids").EnumerateArray()
                .Any(reference => reference.GetString() == itemId)).ToArray();
            foreach (var (field, source, key, required) in new[]
            {
                ("cause_refs", "probable_causes", "cause_id", true),
                ("decision_option_refs", "decision_options", "option_id", false)
            })
            {
                var allowed = associated.SelectMany(block => block.Value.GetProperty("analysis_output")
                    .GetProperty(source).EnumerateArray().Select(value => (block.Key, Text(value, key)!))).ToHashSet();
                var selected = narrative.GetProperty(field).EnumerateArray()
                    .Select(reference => (Text(reference, "analysis_block_id")!, Text(reference, key)!)).ToArray();
                if (selected.Any(reference => !allowed.Contains(reference)))
                {
                    issues.Add(new("DV-03", path + "/" + field, "unbound-analysis-reference", true));
                }

                if (selected.Distinct().Count() != selected.Length || required && !allowed.SetEquals(selected))
                {
                    issues.Add(new("DV-10", path + "/" + field, "analysis-coverage-mismatch"));
                }
            }
        }

        var canonicalFollowups = context.GetProperty("decision_followups").EnumerateArray().ToArray();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var followup in candidate.GetProperty("followup_narratives").EnumerateArray())
        {
            var decision = Text(followup, "decision_id");
            var reference = Text(followup, "followup_ref");
            var matches = canonicalFollowups.Where(item => Text(item, "decision_id") == decision
                && (reference is null || Text(item, "followup_ref") == reference)).ToArray();
            if (matches.Length != 1)
            {
                issues.Add(new("DV-03", "/followup_narratives", "unbound-followup", true));
            }
            else if (!used.Add(Text(matches[0], "followup_ref")!))
            {
                issues.Add(new("DV-03", "/followup_narratives", "duplicate-followup"));
            }

            CheckProse(Text(followup, "detail_fa"), numbers, "/followup_narratives/detail_fa", issues);
        }

        return issues;
    }

    internal static IReadOnlyList<ReportRuleIssue> CheckReview(string inputJson, string outputJson)
    {
        if (!ReportMessageSchema.IsValid("SemanticReviewInput", inputJson))
        {
            return [new("DV-01", "/", "invalid-trusted-review-input", true)];
        }

        if (!ReportMessageSchema.IsValid("SemanticReviewOutput", outputJson))
        {
            return [new("DV-01", "/", "invalid-review-schema")];
        }

        using var input = JsonDocument.Parse(inputJson);
        using var output = JsonDocument.Parse(outputJson);
        var issues = new List<ReportRuleIssue>();
        var claims = Unique(input.RootElement.GetProperty("claims"), "claim_ref", "/claims", issues);
        var rules = Unique(input.RootElement.GetProperty("validation_rules"), "rule_id", "/validation_rules", issues);
        var evidence = Unique(input.RootElement.GetProperty("evidence"), "id", "/evidence", issues)
            .Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var claim in claims.Values)
        {
            CheckRefs(claim.GetProperty("evidence_ids"), evidence, "/claims/evidence_ids", issues);
        }

        foreach (var finding in output.RootElement.GetProperty("findings").EnumerateArray())
        {
            CheckRef(Text(finding, "claim_ref"), claims.Keys.ToHashSet(StringComparer.Ordinal),
                "/findings/claim_ref", issues);
            CheckRef(Text(finding, "rule_id"), rules.Keys.ToHashSet(StringComparer.Ordinal),
                "/findings/rule_id", issues);
            CheckRefs(finding.GetProperty("evidence_ids"), evidence, "/findings/evidence_ids", issues);
        }

        return issues;
    }

    private static string? Text(JsonElement element, string field) =>
        element.TryGetProperty(field, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;

    private static Dictionary<string, JsonElement> Unique(JsonElement array, string key, string path,
        List<ReportRuleIssue> issues, bool hard = true)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            if (!result.TryAdd(Text(item, key)!, item))
            {
                issues.Add(new("DV-03", path, "duplicate-identity", hard));
            }
        }

        return result;
    }

    private static void CheckClaim(JsonElement claim, string path, IReadOnlySet<string> evidence,
        IReadOnlySet<string> numbers, List<ReportRuleIssue> issues)
    {
        if (claim.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        CheckRefs(claim.GetProperty("evidence_ids"), evidence, path + "/evidence_ids", issues);
        CheckProse(Text(claim, "text_fa"), numbers, path + "/text_fa", issues);
    }

    private static void CheckRefs(JsonElement references, IReadOnlySet<string> allowed, string path,
        List<ReportRuleIssue> issues)
    {
        foreach (var reference in references.EnumerateArray())
        {
            CheckRef(reference.GetString(), allowed, path, issues);
        }
    }

    private static void CheckRef(string? reference, IReadOnlySet<string> allowed, string path,
        List<ReportRuleIssue> issues)
    {
        if (reference is not null && !allowed.Contains(reference))
        {
            issues.Add(new("DV-03", path, "unknown-or-unauthorized-reference", true));
        }
    }

    private static void CheckProse(string? prose, IReadOnlySet<string> numbers, string path,
        List<ReportRuleIssue> issues)
    {
        if (prose is null)
        {
            return;
        }

        foreach (Match match in NumberReference.Matches(prose))
        {
            CheckRef(match.Groups[1].Value, numbers, path, issues);
        }

        var remainder = NumberReference.Replace(prose, "");
        // Initial conservative policy: model prose carries no literal digits.
        // Backend renders approved numeric facts, dates and proposal parameters.
        if (remainder.Contains("{{", StringComparison.Ordinal)
            || remainder.Contains("}}", StringComparison.Ordinal) || LiteralDigit.IsMatch(remainder))
        {
            issues.Add(new("DV-08", path, "unbound-numeric-prose"));
        }
    }
}
