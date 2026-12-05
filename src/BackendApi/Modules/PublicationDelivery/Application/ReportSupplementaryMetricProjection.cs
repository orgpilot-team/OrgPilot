using System.Text;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record PreparedSupplementaryResult(string ResultJson, string ProvenanceJson, Guid? ReadReceipt);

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
