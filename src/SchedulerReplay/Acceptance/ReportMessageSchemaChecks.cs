using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;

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

        Console.WriteLine($"PASS {count} shared report schema fixtures and duplicate-member rejection");
    }
}
