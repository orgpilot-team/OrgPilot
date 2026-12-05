using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record PreparedSupplementaryResult(string ResultJson, string ProvenanceJson, Guid? ReadReceipt);

// Backend-only reconstruction. The journal links retain the original receipts and
// tool outcomes, including refusals and truncation; no additional authority is implied.
internal sealed record CumulativeAnalysisInput(string InputJson, string ProvenanceJson,
    IReadOnlyList<CompletedSupplementaryRequest> Requests);

// The projection owns no authorization. It consumes only Backend-proven rows,
// and retained evidence is loaded from immutable Backend input/result records.
internal static class ReportSupplementaryMetricProjection
{
    private const int MaximumResultBytes = 65536;

    internal static Dictionary<string, JsonElement>? Retained(string inputJson, IEnumerable<string> earlierResults)
    {
        if (!ReportMessageSchema.IsValid("AnalysisInput", inputJson))
        {
            return null;
        }

        using var input = JsonDocument.Parse(inputJson);
        var retained = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var item in input.RootElement.GetProperty("evidence").EnumerateArray())
        {
            if (!retained.TryAdd(item.GetProperty("id").GetString()!, item.Clone()))
            {
                return null;
            }
        }

        foreach (var previous in earlierResults)
        {
            if (!ReportSupplementaryEvidenceRules.HasConsistentReferences(previous,
                    retained.Keys.ToHashSet(StringComparer.Ordinal)))
            {
                return null;
            }

            using var result = JsonDocument.Parse(previous);
            foreach (var item in result.RootElement.GetProperty("evidence").EnumerateArray())
            {
                retained.Add(item.GetProperty("id").GetString()!, item.Clone());
            }
        }

        return retained;
    }

    internal static CumulativeAnalysisInput? Expand(AuthorizedAnalysisInput context,
        IReadOnlyList<CompletedSupplementaryRequest> completed)
    {
        if (!completed.Select(item => item.Ordinal).SequenceEqual(Enumerable.Range(1, completed.Count)) ||
            completed.Select(item => item.RequestId).Distinct(StringComparer.Ordinal).Count() != completed.Count ||
            Retained(context.Input.InputJson, completed.Select(item => item.ResultJson)) is not { } retained)
        {
            return null;
        }

        var input = JsonNode.Parse(context.Input.InputJson)!.AsObject();
        var provenance = JsonNode.Parse(context.ProvenanceJson)!.AsObject();
        if (provenance["witness_identities"] is not JsonObject witnesses ||
            witnesses.Count != input["evidence"]!.AsArray().Count ||
            input["evidence"]!.AsArray().Any(item => !witnesses.ContainsKey(item!["id"]!.GetValue<string>())) ||
            witnesses.Any(entry => !ValidIdentities(entry.Value)))
        {
            return null;
        }

        foreach (var request in completed)
        {
            using var result = JsonDocument.Parse(request.ResultJson);
            using var source = JsonDocument.Parse(request.ProvenanceJson);
            var root = result.RootElement;
            if (root.GetProperty("request_id").GetString() != request.RequestId ||
                !source.RootElement.TryGetProperty("witness_identities", out var identities) ||
                identities.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var refs = root.GetProperty("evidence_refs").EnumerateArray().Select(id => id.GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            var entries = identities.EnumerateObject().ToArray();
            if (entries.Length != refs.Count || entries.Any(entry => !refs.Contains(entry.Name)))
            {
                return null;
            }

            foreach (var entry in entries)
            {
                var next = JsonNode.Parse(entry.Value.GetRawText());
                if (!ValidIdentities(next))
                {
                    return null;
                }

                if (witnesses.TryGetPropertyValue(entry.Name, out var prior))
                {
                    // A repeated stable evidence ID must preserve its underlying
                    // independent-witness identity, not just its visible payload.
                    if (!JsonNode.DeepEquals(prior, next))
                    {
                        return null;
                    }
                }
                else
                {
                    witnesses.Add(entry.Name, next);
                }
            }

            foreach (var item in root.GetProperty("evidence").EnumerateArray())
            {
                input["evidence"]!.AsArray().Add(JsonNode.Parse(item.GetRawText()));
            }
        }

        if (witnesses.Count != retained.Count || retained.Keys.Any(id => !witnesses.ContainsKey(id)))
        {
            return null;
        }

        provenance["supplementary_request_ids"] = JsonSerializer.SerializeToNode(
            completed.Select(item => item.RequestId).ToArray());
        var inputJson = input.ToJsonString();
        return ReportMessageSchema.IsValid("AnalysisInput", inputJson)
            ? new(inputJson, provenance.ToJsonString(), completed.ToArray()) : null;
    }

    // Preserve ordered tool outcomes while retaining actual evidence in one place.
    // Neither untrusted selectors nor internal authorization receipts reach the model.
    internal static string? ModelInput(string inputJson, IReadOnlyList<CompletedSupplementaryRequest> requests)
    {
        if (!ReportMessageSchema.IsValid("AnalysisInput", inputJson) ||
            !requests.Select(item => item.Ordinal).SequenceEqual(Enumerable.Range(1, requests.Count)) ||
            requests.Select(item => item.RequestId).Distinct(StringComparer.Ordinal).Count() != requests.Count)
        {
            return null;
        }

        using var input = JsonDocument.Parse(inputJson);
        var ids = input.RootElement.GetProperty("evidence").EnumerateArray()
            .Select(item => item.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        var outcomes = new List<JsonObject>();
        foreach (var request in requests)
        {
            if (!ReportMessageSchema.IsValid("SupplementaryEvidenceResult", request.ResultJson))
            {
                return null;
            }

            var outcome = JsonNode.Parse(request.ResultJson)!.AsObject();
            if (outcome["request_id"]!.GetValue<string>() != request.RequestId ||
                outcome["evidence_refs"]!.AsArray().Any(id => !ids.Contains(id!.GetValue<string>())))
            {
                return null;
            }

            outcome["evidence"] = new JsonArray();
            outcomes.Add(outcome);
        }

        var payload = JsonSerializer.Serialize(new
        {
            schema_version = "1.0",
            analysis_input = input.RootElement,
            supplementary_results = outcomes
        });
        return ReportMessageSchema.IsValid("AnalyzerModelInput", payload) ? payload : null;
    }

    private static bool ValidIdentities(JsonNode? value)
    {
        if (value is not JsonArray { Count: > 0 } array ||
            array.Any(item => item is not JsonValue scalar ||
                !scalar.TryGetValue<string>(out var text) || string.IsNullOrWhiteSpace(text)))
        {
            return false;
        }

        return array.Select(item => item!.GetValue<string>()).Distinct(StringComparer.Ordinal).Count() == array.Count;
    }

    internal static PreparedSupplementaryResult? Build(string requestId, RegisteredMetricRead read,
        IReadOnlyDictionary<string, JsonElement> retained)
    {
        if (read.Outcome is not ("available" or "data_unavailable" or "refused_out_of_scope" or "invalid_request") ||
            (read.Outcome == "available") != (read.Rows.Count > 0) ||
            read.Rows.Count > RegisteredMetricSelection.MaximumRecords)
        {
            return null;
        }

        var newRecords = new List<JsonElement>();
        var refs = new List<string>();
        var witnesses = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var row in read.Rows)
        {
            var metric = row.Metric;
            var record = JsonSerializer.SerializeToElement(new
            {
                id = metric.Id, kind = "metric", entity_id = metric.ScopeId, period_start = metric.Period,
                period_end = metric.Period,
                payload = new
                {
                    kpi_id = metric.KpiId, dimension_type = metric.DimensionType, dimension_value = metric.DimensionValue,
                    measure = metric.KpiId, value = metric.Value, unit = metric.Unit,
                    query_id = metric.QueryId, definition_id = metric.DefinitionId, precision = metric.Precision
                },
                source_refs = new[] { metric.QueryId }
            });
            if (retained.TryGetValue(metric.Id, out var existing))
            {
                if (!JsonElement.DeepEquals(existing, record))
                {
                    return null;
                }
            }
            else
            {
                newRecords.Add(record);
            }

            var identities = row.Dependencies.Select(dependency => "source:" + dependency)
                .Append("query:" + metric.QueryId).Append("definition:" + metric.DefinitionId)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (!witnesses.TryAdd(metric.Id, identities))
            {
                return null;
            }

            refs.Add(metric.Id);
        }

        var hasRead = read.Outcome is "available" or "data_unavailable";
        string Result(string status, bool truncated, string? message) => JsonSerializer.Serialize(new
        {
            schema_version = "1.0", request_id = requestId, status, evidence = newRecords,
            evidence_refs = refs, truncated, message_fa = message
        });
        string Provenance() => JsonSerializer.Serialize(new
        {
            read_result_hash = hasRead ? read.ReceiptHash : null,
            witness_identities = witnesses
        });
        var result = Result(read.Outcome, read.Truncated, read.Outcome switch
        {
            "available" when read.Truncated => "نتیجه به سقف مجاز محدود شده است.",
            "data_unavailable" => "شاهد قابل تأیید برای این درخواست در دسترس نیست.",
            "refused_out_of_scope" => "این درخواست در محدوده مجاز نیست.",
            "invalid_request" => "درخواست معتبر یا پشتیبانی‌شده نیست.",
            _ => null
        });
        var provenance = Provenance();
        if (Encoding.UTF8.GetByteCount(result) > MaximumResultBytes ||
            Encoding.UTF8.GetByteCount(provenance) > MaximumResultBytes)
        {
            newRecords.Clear();
            refs.Clear();
            witnesses.Clear();
            result = Result("limit_reached", true, "حجم شواهد از حد مجاز فراتر است.");
            provenance = Provenance();
        }

        return ReportSupplementaryEvidenceRules.HasConsistentReferences(result,
                retained.Keys.ToHashSet(StringComparer.Ordinal))
            ? new(result, provenance, hasRead ? read.QueryId : null) : null;
    }
}
