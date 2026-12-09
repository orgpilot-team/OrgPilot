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
                var parsed = new List<ScriptedInput>();
                foreach (var entry in document.RootElement.EnumerateArray())
                {
                    var kind = Required(entry, "type");
                    var attachmentName = kind == "upload" ? Required(entry, "attachment") : null;
                    var attachment = attachmentName is null ? null : await PinAttachmentAsync(root, attachmentName, cancellationToken);
                    parsed.Add(new ScriptedInput(
                    Required(entry, "input_id"), entry.GetProperty("day").GetInt32(),
                    entry.GetProperty("date").Deserialize<DateOnly>(), Required(entry, "manager_id"),
                    kind, parsed.Count, Required(entry, "content_fa"), attachment, attachmentName,
                    kind == "decision" ? Required(entry, "decision_id") : null));
                }
                events = parsed.ToArray();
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

            var identity = new
            {
                Name = configuration["Replay:Name"] ?? "evaluation",
                Version = "durable-replay-v1",
                sources,
                script,
                profileReference
            };
            var attachments = events.Where(x => x.Attachment is not null).Select(x => new { x.Id, x.Attachment }).ToArray();
            var id = attachments.Length == 0 ? ConfigurationFingerprint.Of(identity) : ConfigurationFingerprint.Of(new { identity, attachments });
            var requiresInteractions = configuration.GetValue<bool>("AgentReports:Enabled");
            if (requiresInteractions)
            {
                id = ConfigurationFingerprint.Of(new { pinnedReplay = id, requiresInteractions });
            }
            await using var calendarStream = await archive.OpenVerifiedAsync(sources.Calendar, cancellationToken);
            var calendar = ReplayCalendar.Read(id, calendarStream);
            if (events.Any(entry => entry.Day < 1 || entry.Day > calendar.LastDropDay ||
                entry.Date != calendar.CutoffFor(entry.Day)))
            {
                throw new InvalidDataException("A scripted event date differs from the pinned calendar.");
            }

            _inputs = new(root, calendar, sources, script, events, profile, requiresInteractions);
            return _inputs;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<ArchiveReference> PinAttachmentAsync(string root, string name, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Contains('\\') || name.Contains(':') ||
            name.Split('/').Any(part => part is "." or ".." or "") || name.Any(char.IsControl))
            throw new InvalidDataException("Invalid attachment path.");
        var segments = name.Split('/');
        if (segments.Length != 2 || segments[0] != "uploads")
            throw new InvalidDataException("Attachments must be in the uploads directory.");
        var directory = Path.Combine(root, segments[0]);
        var file = Path.Combine(directory, segments[1]);
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0 || new FileInfo(file).Length > 1024 * 1024)
            throw new InvalidDataException("Attachment is not an eligible regular file.");
        return await PinnedDrop.StoreAsync(file, archive, token);
    }

    private static string Required(JsonElement element, string name) =>
        element.GetProperty(name).GetString() is { Length: > 0 } text
            ? text : throw new InvalidDataException($"A scripted event is missing {name}.");
}

internal sealed record ScriptedInput(string Id, int Day, DateOnly Date, string ManagerId, string Kind, int Position,
    string? Content = null, ArchiveReference? Attachment = null, string? AttachmentName = null, string? DecisionId = null);

internal sealed record EvaluationInputs(string Root, ReplayCalendar Calendar, SnapshotInputReferences Sources,
    ArchiveReference? Script, IReadOnlyList<ScriptedInput> Events, ReplayCommandProfile? CommandProfile, bool RequiresManagerInteractions = false);
