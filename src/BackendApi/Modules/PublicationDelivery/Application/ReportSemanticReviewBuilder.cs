using System.Text.Json;
using System.Text.Json.Nodes;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// This is a projection of already authorized context, not an authorization decision.
// The Output Validator must complete all required deterministic gates before using it.
internal static class ReportSemanticReviewBuilder
{
    internal const string RuleVersion = "1.0";

    private static readonly (string Id, string Rubric)[] Rules =
    [
        ("SV-01", "Assess the actual relevance and support of cited witnesses, including contradictory evidence."),
        ("SV-02", "Do not interpret correlation or temporal coincidence as proven causation."),
        ("SV-03", "Assess alternative explanations honestly; absence of evidence is not proof of rejection."),
        ("SV-04", "Preserve missing data, confounding factors, attribution limitations and uncertainty."),
        ("SV-05", "Assess decision relevance and distinguish proposed effects from observed effects."),
        ("SV-06", "Reject individual blame, ranking or unsupported personnel attribution."),
        ("SV-07", "Preserve approved analytical and decision meanings, source associations and canonical facts; introduce no new claims."),
        ("SV-08", "Do not increase certainty, remove material caveats or misrepresent the approved analysis.")
    ];

    internal static string? ForAnalysis(string candidateRef, string authorizedInput, string candidate,
        string? modelInputJson = null)
    {
        RequireSchema("AnalysisInput", authorizedInput);
        RequireSchema("AnalysisOutput", candidate);
        using var input = JsonDocument.Parse(authorizedInput);
        using var output = JsonDocument.Parse(candidate);
        var claims = new List<Claim>();
        var root = output.RootElement;
        AddSupported(claims, root.GetProperty("summary"), "/summary");
        foreach (var field in new[] { "impact", "probable_causes", "alternative_causes", "limitations" })
        {
            var index = 0;
            foreach (var item in root.GetProperty(field).EnumerateArray())
            {
                AddSupported(claims, item, "/" + field + "/" + index++);
            }
        }

        var optionIndex = 0;
        foreach (var option in root.GetProperty("decision_options").EnumerateArray())
        {
            var prefix = "/decision_options/" + optionIndex++;
            var references = References(option);
            // Retain the structured parameters and confidence, including explicit nulls.
            // These are proposals, not observations or confirmed decisions.
            var proposal = "پارامترهای پیشنهادی: " + JsonSerializer.Serialize(new
            {
                option_id = option.GetProperty("option_id"),
                confidence = option.GetProperty("confidence"),
                estimated_effect_ref = option.GetProperty("estimated_effect_ref"),
                cost_ref = option.GetProperty("cost_ref"),
                proposed_owner_entity_id = option.GetProperty("proposed_owner_entity_id"),
                deadline_proposal = option.GetProperty("deadline_proposal"),
                success_metric_proposal = option.GetProperty("success_metric_proposal")
            });
            Add(claims, prefix + "/action_fa", option.GetProperty("action_fa").GetString(), references, proposal);
            Add(claims, prefix + "/risk_fa", option.GetProperty("risk_fa").GetString(), references, proposal);
            Add(claims, prefix + "/cost_fa", option.GetProperty("cost_fa").GetString(), references, proposal);
            AddSupported(claims, option.GetProperty("expected_effect"), prefix + "/expected_effect");
        }

        if (claims.Count == 0)
        {
            return null;
        }

        // Include the complete authorized model-visible evidence, not just cited rows.
        JsonElement? outcomes = null;
        if (modelInputJson is not null)
        {
            RequireSchema("AnalyzerModelInput", modelInputJson);
            using var modelInput = JsonDocument.Parse(modelInputJson);
            if (!JsonElement.DeepEquals(modelInput.RootElement.GetProperty("analysis_input"), input.RootElement))
            {
                throw new InvalidDataException("Review input does not match the actual Analyzer context.");
            }

            outcomes = modelInput.RootElement.GetProperty("supplementary_results").Clone();
        }

        return Serialize(candidateRef, "analyzer", claims, input.RootElement.GetProperty("evidence"), Rules.Take(6),
            outcomes);
    }

    internal static string ForWriter(string candidateRef, string authorizedInput, string candidate)
    {
        RequireSchema("WriterInput", authorizedInput);
        RequireSchema("WriterOutput", candidate);
        using var input = JsonDocument.Parse(authorizedInput);
        using var output = JsonDocument.Parse(candidate);
        var root = input.RootElement;
        var facts = new List<Fact>();
        var context = root.GetProperty("report_context");
        var approvedBlocks = root.GetProperty("validated_insights");
        var approvedNumbers = root.GetProperty("approved_numbers");

        // Canonical facts and accepted analysis only; never fetch or send raw Analyzer input.
        AddFact(facts, "canonical_fact", "report_context", context, ["report-context"]);
        AddFact(facts, "canonical_fact", "manager_context", root.GetProperty("manager_context"), ["manager-context"]);
        foreach (var number in approvedNumbers.EnumerateArray())
        {
            AddFact(facts, "canonical_fact", "approved_number", number, [number.GetProperty("id").GetString()!]);
        }

        foreach (var block in approvedBlocks.EnumerateArray())
        {
            var blockId = block.GetProperty("analysis_block_id").GetString()!;
            var outputBlock = block.GetProperty("analysis_output");
            // Keep each accepted block, its limitations and its item associations together.
            AddFact(facts, "accepted_claim", "accepted_analysis", block, [blockId]);
            foreach (var limitation in outputBlock.GetProperty("limitations").EnumerateArray())
            {
                AddFact(facts, "limitation", "accepted_limitation", limitation, [blockId]);
            }
        }

        var claims = new List<Claim>();
        var candidateRoot = output.RootElement;
        // The entire compact authorized context is available to the reviewer. Explicit
        // references remain in the narrative metadata, not model-generated authority.
        Add(claims, "/summary_fa", candidateRoot.GetProperty("summary_fa").GetString(), [], null);
        Add(claims, "/health_summary_fa", candidateRoot.GetProperty("health_summary_fa").GetString(), [], null);
        var index = 0;
        foreach (var narrative in candidateRoot.GetProperty("item_narratives").EnumerateArray())
        {
            var prefix = "/item_narratives/" + index++;
            var associations = "ارجاعات تأییدشده: " + JsonSerializer.Serialize(new
            {
                item_id = narrative.GetProperty("item_id"),
                cause_refs = narrative.GetProperty("cause_refs"),
                decision_option_refs = narrative.GetProperty("decision_option_refs")
            });
            var blockRefs = narrative.GetProperty("cause_refs").EnumerateArray()
                .Concat(narrative.GetProperty("decision_option_refs").EnumerateArray())
                .Select(reference => reference.GetProperty("analysis_block_id").GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            var refs = facts.Where(fact => fact.kind == "accepted_claim"
                    && fact.source_refs.Any(blockRefs.Contains))
                .Select(fact => fact.id).ToArray();
            foreach (var field in new[] { "title_fa", "narrative_fa", "suggested_question_fa" })
            {
                Add(claims, prefix + "/" + field, narrative.GetProperty(field).GetString(), refs, associations);
            }
        }

        index = 0;
        foreach (var followup in candidateRoot.GetProperty("followup_narratives").EnumerateArray())
        {
            var association = "ارجاع پیگیری: " + followup.GetProperty("decision_id").GetString()
                + (followup.TryGetProperty("followup_ref", out var reference) ? "/" + reference.GetString() : "");
            Add(claims, "/followup_narratives/" + index++ + "/detail_fa",
                followup.GetProperty("detail_fa").GetString(), [], association);
        }

        return Serialize(candidateRef, "writer", claims, facts, Rules);
    }

    private static void AddSupported(List<Claim> claims, JsonElement value, string path)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        var qualifiers = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var key in new[] { "confidence", "assessment", "kind", "reason" })
        {
            if (value.TryGetProperty(key, out var item))
            {
                qualifiers[key] = item;
            }
        }

        Add(claims, path + "/text_fa", value.GetProperty("text_fa").GetString(), References(value),
            qualifiers.Count == 0 ? null : "قیدهای ادعا: " + JsonSerializer.Serialize(qualifiers));
    }

    private static string[] References(JsonElement value) =>
        value.GetProperty("evidence_ids").EnumerateArray().Select(reference => reference.GetString()!).ToArray();

    private static void Add(List<Claim> claims, string path, string? text, string[] references, string? qualifiers)
    {
        if (text is not null)
        {
            claims.Add(new("claim-" + (claims.Count + 1), path, text, references, qualifiers));
        }
    }

    private static void AddFact(List<Fact> facts, string kind, string label, JsonElement value, string[] references)
    {
        facts.Add(new("fact-" + (facts.Count + 1), kind, label + ": " + value.GetRawText(), references));
    }

    private static string Serialize(string candidateRef, string type, List<Claim> claims, object evidence,
        IEnumerable<(string Id, string Rubric)> rules, JsonElement? supplementaryResults = null)
    {
        var result = JsonSerializer.Serialize(new
        {
            schema_version = "1.0",
            candidate_type = type,
            candidate_ref = candidateRef,
            claims,
            evidence,
            validation_rules = rules.Select(rule => new { rule_id = rule.Id, rubric = rule.Rubric, version = RuleVersion })
        });
        if (supplementaryResults is { } outcomes)
        {
            // These are read limitations, not new witnesses. Keep the original
            // evidence identity space and do not expose model or query receipts.
            var projection = JsonNode.Parse(result)!.AsObject();
            projection["supplementary_results"] = JsonNode.Parse(outcomes.GetRawText());
            result = projection.ToJsonString();
        }

        RequireSchema("SemanticReviewInput", result);
        return result;
    }

    private static void RequireSchema(string type, string json)
    {
        if (!ReportMessageSchema.IsValid(type, json))
        {
            throw new InvalidDataException("Invalid semantic review projection: " + type);
        }
    }

    private sealed record Claim(string claim_ref, string field_path, string text_fa,
        string[] evidence_ids, string? uncertainty_fa);
    private sealed record Fact(string id, string kind, string text_fa, string[] source_refs);
}
