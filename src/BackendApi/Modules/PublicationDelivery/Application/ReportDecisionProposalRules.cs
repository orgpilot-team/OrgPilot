using System.Text.Json;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

// DV-12/13 for the currently supported, reauthorized Analyzer projection.
// Incomplete options may remain proposals; only the Decision use case may
// turn a complete compatible option into a confirmable card.
internal static class ReportDecisionProposalRules
{
    internal static IReadOnlyList<ReportRuleIssue> Check(string inputJson, string outputJson,
        IReadOnlySet<string> ownerScopes)
    {
        using var input = JsonDocument.Parse(inputJson);
        using var output = JsonDocument.Parse(outputJson);
        var signal = input.RootElement.GetProperty("signal");
        var definition = input.RootElement.GetProperty("kpi_definition");
        var cutoff = signal.GetProperty("observed_on").Deserialize<DateOnly>();
        var evidence = input.RootElement.GetProperty("evidence").EnumerateArray()
            .Where(item => item.GetProperty("kind").GetString() == "metric")
            .ToDictionary(item => item.GetProperty("id").GetString()!, StringComparer.Ordinal);
        var issues = new List<ReportRuleIssue>();
        var index = 0;
        foreach (var option in output.RootElement.GetProperty("decision_options").EnumerateArray())
        {
            var path = "/decision_options/" + index++;
            if (option.GetProperty("proposed_owner_entity_id").GetString() is { } owner &&
                !ownerScopes.Contains(owner))
            {
                issues.Add(new("DV-12", path + "/proposed_owner_entity_id", "unbound-decision-owner", true));
            }

            var deadline = option.GetProperty("deadline_proposal");
            if (deadline.ValueKind != JsonValueKind.Null && deadline.Deserialize<DateOnly>() < cutoff)
            {
                issues.Add(new("DV-12", path + "/deadline_proposal", "deadline-before-observation"));
            }

            var metric = option.GetProperty("success_metric_proposal");
            if (metric.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            CheckMetric(metric, "target_kpi_id", "target_entity_id", "target_value_ref",
                "proposed_target_value", path + "/success_metric_proposal");
            var guardrailIndex = 0;
            foreach (var guardrail in metric.GetProperty("guardrails").EnumerateArray())
            {
                CheckMetric(guardrail, "kpi_id", "entity_id", "limit_ref", "proposed_limit_value",
                    path + "/success_metric_proposal/guardrails/" + guardrailIndex++);
            }
        }

        return issues;

        void CheckMetric(JsonElement proposal, string kpiField, string scopeField, string refField,
            string valueField, string path)
        {
            var kpi = proposal.GetProperty(kpiField).GetString();
            var scope = proposal.GetProperty(scopeField).GetString();
            if (scope is null || !ownerScopes.Contains(scope))
            {
                issues.Add(new("DV-13", path + "/" + scopeField, "unbound-decision-metric-scope", true));
                return;
            }

            // The current same-day input carries exactly one independently verified
            // definition. Do not silently approve a different KPI's target/limit.
            // Supplementary KPI definitions will extend this gate when available.
            if (definition.ValueKind == JsonValueKind.Null ||
                kpi != signal.GetProperty("kpi_id").GetString() ||
                scope != signal.GetProperty("entity_id").GetString())
            {
                issues.Add(new("DV-13", path, "unverified-decision-metric"));
                return;
            }

            var direction = definition.GetProperty("direction").GetInt32();
            var comparison = proposal.GetProperty("comparison").GetString();
            if (direction == 1 && comparison is not ("gt" or "gte") ||
                direction == -1 && comparison is not ("lt" or "lte") ||
                direction is not (1 or -1))
            {
                issues.Add(new("DV-13", path + "/comparison", "incompatible-kpi-direction"));
            }

            if (proposal.GetProperty(refField).GetString() is { } reference)
            {
                if (!evidence.TryGetValue(reference, out var item))
                {
                    issues.Add(new("DV-13", path + "/" + refField, "unknown-decision-value", true));
                    return;
                }

                var payload = item.GetProperty("payload");
                if (item.GetProperty("entity_id").GetString() != scope ||
                    payload.GetProperty("kpi_id").GetString() != kpi ||
                    payload.GetProperty("unit").GetString() != definition.GetProperty("unit").GetString() ||
                    payload.GetProperty("dimension_value").ValueKind != JsonValueKind.Null ||
                    payload.GetProperty("value").ValueKind != JsonValueKind.Number ||
                    !payload.GetProperty("value").TryGetDecimal(out _))
                {
                    issues.Add(new("DV-13", path + "/" + refField, "incompatible-decision-value"));
                }
            }
            else if (proposal.TryGetProperty(valueField, out var value) && !value.TryGetDecimal(out _))
            {
                issues.Add(new("DV-13", path + "/" + valueField, "unsupported-proposal-value"));
            }
            // Null without an explicit value is an incomplete proposal, not a
            // validated card. Do not invent a default target or guardrail.
        }
    }
}
