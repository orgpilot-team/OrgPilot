using System.Text.Json;
using OrgPilot.BackendApi.Modules.Configuration;
using OrgPilot.Foundation.Archive;
using OrgPilot.Foundation.Replay;

namespace OrgPilot.BackendApi.Modules.RunControl;

internal sealed class ReplayDataset(IConfiguration configuration, IProtectedFileArchive archive)
{
    private readonly SemaphoreSlim _lock = new(1);
    private EvaluationInputs? _inputs;

    public async Task<EvaluationInputs> ReadAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_inputs is not null)
            {
                return _inputs;
            }

            var root = configuration["DATA_DIR"] ?? throw new InvalidOperationException("DATA_DIR is required for replay.");
            var sources = await SnapshotInputReferences.PinAsync(root, archive, cancellationToken);
            var scriptPath = Path.Combine(root, "manager_inputs", "scripted_inputs.json");
            ArchiveReference? script = null;
            ScriptedInput[] events = [];
            ReplayCommandProfile? profile = null;
            ArchiveReference? profileReference = null;
            if (File.Exists(scriptPath))
            {
                script = await PinnedDrop.StoreAsync(scriptPath, archive, cancellationToken);
                await using var scriptStream = await archive.OpenVerifiedAsync(script, cancellationToken);
                using var document = await JsonDocument.ParseAsync(scriptStream, cancellationToken: cancellationToken);
                events = document.RootElement.EnumerateArray().Select((entry, position) => new ScriptedInput(
                    Required(entry, "input_id"), entry.GetProperty("day").GetInt32(),
                    entry.GetProperty("date").Deserialize<DateOnly>(), Required(entry, "manager_id"),
                    Required(entry, "type"), position)).ToArray();
                if (events.Select(entry => entry.Id).Distinct(StringComparer.Ordinal).Count() != events.Length)
                {
                    throw new InvalidDataException("Scripted event IDs must be unique.");
                }

                if (configuration["Replay:CommandProfile"] is { Length: > 0 } profilePath)
                {
                    profileReference = await PinnedDrop.StoreAsync(profilePath, archive, cancellationToken);
                    await using var profileStream = await archive.OpenVerifiedAsync(profileReference, cancellationToken);
                    profile = await ReplayCommandProfile.ReadAsync(profileStream, cancellationToken);
                    if (!profile.MatchesScript(document.RootElement))
                    {
                        throw new InvalidDataException("The evaluation grants do not match the pinned script.");
                    }
                }
            }

            var id = ConfigurationFingerprint.Of(new
            {
                Name = configuration["Replay:Name"] ?? "evaluation",
                Version = "durable-replay-v1",
                sources,
                script,
                profileReference
            });
            await using var calendarStream = await archive.OpenVerifiedAsync(sources.Calendar, cancellationToken);
            var calendar = ReplayCalendar.Read(id, calendarStream);
            if (events.Any(entry => entry.Day < 1 || entry.Day > calendar.LastDropDay ||
                entry.Date != calendar.CutoffFor(entry.Day)))
            {
                throw new InvalidDataException("A scripted event date differs from the pinned calendar.");
            }

            _inputs = new(root, calendar, sources, script, events, profile);
            return _inputs;
        }
        finally
        {
            _lock.Release();
        }
    }

    private static string Required(JsonElement element, string name) =>
        element.GetProperty(name).GetString() is { Length: > 0 } text
            ? text : throw new InvalidDataException($"A scripted event is missing {name}.");
}

internal sealed record ScriptedInput(string Id, int Day, DateOnly Date, string ManagerId, string Kind, int Position);

internal sealed record EvaluationInputs(string Root, ReplayCalendar Calendar, SnapshotInputReferences Sources,
    ArchiveReference? Script, IReadOnlyList<ScriptedInput> Events, ReplayCommandProfile? CommandProfile);
