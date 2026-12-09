using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Configuration;

namespace OrgPilot.Foundation.Replay;

// Keep the individual archive addresses, not just the combined version hashes.
// A historical snapshot can therefore reopen its own inputs after a source changes.
public sealed record SnapshotInputReferences(ArchiveReference Calendar, ArchiveReference MonthlyTargets,
    ArchiveReference KpiDictionary, ArchiveReference ReferenceViews, ArchiveReference EscalationRules,
    ArchiveReference WorkflowDefinitions, ArchiveReference Units, ArchiveReference Teams,
    ArchiveReference Managers, ArchiveReference Staff, ArchiveReference AccessMatrix)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ArchiveReference? DecisionHistory { get; init; }

    public string OrganizationHash() => Hash([Units, Teams, Managers, Staff, AccessMatrix]);

    public string PolicyHash() => Hash([ReferenceViews, EscalationRules, WorkflowDefinitions]);

    public static async Task<SnapshotInputReferences> PinAsync(string dataDirectory, IProtectedFileArchive archive,
        CancellationToken cancellationToken = default)
        => await PinCoreAsync(dataDirectory, archive, null, cancellationToken);

    public static async Task<SnapshotInputReferences> PinProductAsync(string dataDirectory,
        IProtectedFileArchive archive, ConfigurationVersionReferences active, CancellationToken cancellationToken = default)
    {
        if (active.OrganizationRevisionId is null)
        {
            throw new InvalidDataException("Product preparation requires an approved organization.");
        }
        // Archive the actual immutable registration manifest. Its hash is not a
        // parity receipt and it is not parsed by the baseline dictionary reader.
        await using var manifest = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Kind = "product-registry-v1",
            active.OrganizationRevisionId,
            active.KpiVersions,
            active.Version
        }));
        var registryManifest = await archive.StoreAsync(manifest, cancellationToken);
        return await PinCoreAsync(dataDirectory, archive, registryManifest, cancellationToken);
    }

    private static async Task<SnapshotInputReferences> PinCoreAsync(string dataDirectory,
        IProtectedFileArchive archive, ArchiveReference? productManifest, CancellationToken cancellationToken)
    {
        async Task<ArchiveReference> PinFileAsync(string path)
        {
            await using var stream = File.OpenRead(Path.Combine(dataDirectory, path));
            return await archive.StoreAsync(stream, cancellationToken);
        }

        const string historyPath = "history/decisions_history.csv";
        return new(await PinFileAsync("calendar/calendar_days.csv"),
            await PinFileAsync("config/monthly_targets.csv"),
            productManifest ?? await PinFileAsync("config/kpi_dictionary.csv"),
            await PinFileAsync("config/reference_views.sql"),
            await PinFileAsync("config/escalation_rules.csv"),
            await PinFileAsync("config/workflow_definitions.csv"),
            productManifest ?? await PinFileAsync("org/units.csv"),
            productManifest ?? await PinFileAsync("org/teams.csv"),
            productManifest ?? await PinFileAsync("org/managers.csv"),
            productManifest ?? await PinFileAsync("org/staff.csv"),
            productManifest ?? await PinFileAsync("org/access_matrix.csv"))
        {
            DecisionHistory = File.Exists(Path.Combine(dataDirectory, historyPath))
                ? await PinFileAsync(historyPath) : null
        };
    }
    private static string Hash(ArchiveReference[] references) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(references)));
}
