using System.Text.Json;
using OrgPilot.BackendApi.Modules.PublicationDelivery;

namespace OrgPilot.Acceptance;

internal static class ReportMessageSchemaChecks
{
    internal static void Run()
    {
        using var stream = typeof(ReportMessageSchemaChecks).Assembly
            .GetManifestResourceStream("agent-report-v1.fixtures.json")
            ?? throw new InvalidOperationException("Shared report schema fixtures are missing.");
        using var fixtures = JsonDocument.Parse(stream);
        var count = 0;
        foreach (var fixture in fixtures.RootElement.EnumerateArray())
        {
            var messageType = fixture.GetProperty("message_type").GetString()!;
            var expected = fixture.GetProperty("valid").GetBoolean();
            var payload = fixture.GetProperty("payload").GetRawText();
            if (ReportMessageSchema.IsValid(messageType, payload) != expected)
            {
                throw new InvalidDataException($"Shared report schema fixture failed: {messageType} (expected {expected}).");
            }

            count++;
        }

        if (ReportMessageSchema.IsValid("AnalysisInput", """{"schema_version":"1.0","schema_version":"1.0"}"""))
        {
            throw new InvalidDataException("Duplicate JSON member accepted.");
        }

        var cutoff = new DateOnly(2026, 11, 30);
        const string history = """
            {"operation_id":"metric_history","parameters":{"kpi_id":"KPI","entity_id":"ORG",
            "period_start":"2026-11-01","period_end":"2026-11-30"}}
            """;
        if (ReportSupplementaryEvidenceRules.Parse(history, cutoff)?.OperationId != "metric_history" ||
            ReportSupplementaryEvidenceRules.Parse(history.Replace("2026-11-30", "2026-12-01"), cutoff) is not null ||
            ReportSupplementaryEvidenceRules.Parse(history.Replace("2026-11-01", "2026-12-01"), cutoff) is not null)
        {
            throw new InvalidDataException("Supplementary evidence interval is not pinned to the report cutoff.");
        }

        const string existingOnly = """
            {"schema_version":"1.0","request_id":"r","status":"available","evidence":[],
            "evidence_refs":["N1"],"truncated":false,"message_fa":null}
            """;
        if (!ReportSupplementaryEvidenceRules.HasConsistentReferences(existingOnly,
                new HashSet<string>(["N1"], StringComparer.Ordinal)) ||
            ReportSupplementaryEvidenceRules.HasConsistentReferences(existingOnly,
                new HashSet<string>(StringComparer.Ordinal)))
        {
            throw new InvalidDataException("Supplementary evidence result cannot refer to an unretained witness.");
        }

        Console.WriteLine($"PASS {count} shared report schema fixtures and duplicate-member rejection");
    }
}
