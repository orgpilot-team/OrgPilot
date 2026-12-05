using System.Globalization;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal static class FormalBriefNumbers
{
    private readonly record struct Observation(string KpiId, string EntityId, string Dimension, DateOnly Date, decimal Value);

    // Run after schema validation. The proof list comes from the Backend's reauthorized evidence for this brief.
    // It is deliberately independent of the model candidate and of the JSON-provided query identifiers.
    internal static bool Matches(JsonElement brief, IReadOnlyList<ReportEvidenceNumber> evidence)
    {
        var observations = evidence.Select(proof =>
            (new Observation(proof.Measure, proof.ScopeId, proof.DimensionValue ?? "", proof.Period, proof.Value),
                proof.SourceQueryId)).ToHashSet();
        var numbers = new HashSet<Observation>();
        if (!Collect(brief.GetProperty("numbers"), numbers))
        {
            return false;
        }

        foreach (var item in brief.GetProperty("items").EnumerateArray())
        {
            var itemNumbers = new HashSet<Observation>();
            if (item.TryGetProperty("evidence", out var itemEvidence) && !Collect(itemEvidence, itemNumbers))
            {
                return false;
            }

            if (item.GetProperty("value").ValueKind != JsonValueKind.Null &&
                (ReadObservation(item) is not { } observation ||
                    !numbers.Contains(observation) && !itemNumbers.Contains(observation)))
            {
                return false;
            }
        }

        return true;

        bool Collect(JsonElement array, HashSet<Observation> approved)
        {
            foreach (var number in array.EnumerateArray())
            {
                if (number.GetProperty("value").ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                if (ReadObservation(number) is not { } observation || !number.TryGetProperty("query_id", out var query) ||
                    string.IsNullOrWhiteSpace(query.GetString()) || !observations.Contains((observation, query.GetString()!)))
                {
                    return false;
                }

                approved.Add(observation);
            }

            return true;
        }
    }

    private static Observation? ReadObservation(JsonElement number)
    {
        var observed = number.GetProperty("value");
        if (!observed.TryGetDecimal(out var value) ||
            !JsonElement.DeepEquals(observed, JsonSerializer.SerializeToElement(value)) ||
            !DateOnly.TryParseExact(number.GetProperty("kpi_date").GetString(), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return null;
        }

        return new(number.GetProperty("kpi_id").GetString()!, number.GetProperty("entity_id").GetString()!,
            number.GetProperty("dim").GetString()!, date, value);
    }
}
