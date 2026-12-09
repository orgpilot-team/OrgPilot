using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record ExportReceipt(string RelativePath, string ArtifactRef, string ContentHash,
    string TraceId, DateTimeOffset ExportedAt);

internal interface ISubmissionReceiptStore
{
    Task<bool> ReserveAsync(string path, string artifactRef, string hash, string traceId, CancellationToken token);

    Task<ExportReceipt?> CompleteAsync(string path, string artifactRef, string hash, CancellationToken token);
}

internal sealed class SubmissionExporter(SubmissionSchemas schemas, SubmissionDirectory directory,
    ISubmissionReceiptStore receipts)
{
    // Only Publisher or the validated QA result handler may supply the immutable artifact reference and payload.
    internal Task<ExportReceipt> ExportBriefAsync(string artifactRef, int reportDay, string managerId,
        string json, string traceId, IReadOnlyList<ReportEvidenceNumber> evidence, CancellationToken token) => ExportAsync(
        artifactRef,
        ["briefs", "day_" + reportDay.ToString("D3", CultureInfo.InvariantCulture), FileName(managerId)],
        "brief_schema.json", json, traceId, document => reportDay > 0 &&
            document.GetProperty("report_day").TryGetInt32(out var day) && day == reportDay &&
            document.GetProperty("manager_id").GetString() == managerId &&
            FormalBriefNumbers.Matches(document, evidence), token);

    internal Task<ExportReceipt> ExportAnswerAsync(string artifactRef, string questionId, string json,
        string traceId, CancellationToken token) => ExportAsync(artifactRef, ["qa", FileName(questionId)],
        "qa_answer_schema.json", json, traceId,
        document => document.GetProperty("question_id").GetString() == questionId, token);

    private async Task<ExportReceipt> ExportAsync(string artifactRef, string[] path, string schema, string json,
        string traceId, Func<JsonElement, bool> matchesContext, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        var contents = Encoding.UTF8.GetBytes(json);
        using var document = JsonDocument.Parse(contents);
        if (!schemas.IsValid(schema, document.RootElement) || !matchesContext(document.RootElement))
        {
            throw new InvalidDataException("The submission artifact violates its schema, export identity or evidence binding.");
        }

        var relativePath = string.Join('/', path);
        var hash = Convert.ToHexStringLower(SHA256.HashData(contents));
        if (!await receipts.ReserveAsync(relativePath, artifactRef, hash, traceId, token))
        {
            throw new InvalidOperationException("The submission path already belongs to a different artifact.");
        }

        await directory.WriteAsync(path, contents, hash, token);
        return await receipts.CompleteAsync(relativePath, artifactRef, hash, token)
            ?? throw new InvalidOperationException("The submission export receipt could not be settled.");
    }

    private static string FileName(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (id.EndsWith('.') || char.IsWhiteSpace(id[0]) || char.IsWhiteSpace(id[^1]) ||
            id.Any(character => char.IsControl(character) || "<>:\"/\\|?*".Contains(character)))
        {
            throw new ArgumentException("An artifact identifier must be a single portable file name.", nameof(id));
        }

        var stem = id.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                stem.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[3]))
        {
            throw new ArgumentException("An artifact identifier cannot be a device name.", nameof(id));
        }

        return id + ".json";
    }
}
