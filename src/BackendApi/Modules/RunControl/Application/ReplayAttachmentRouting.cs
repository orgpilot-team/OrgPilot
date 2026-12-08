namespace OrgPilot.BackendApi.Modules.RunControl;

// The current scripted-input format has no attachment ID on questions. An explicit
// reference to an attachment can use the unique upload by the same manager that day.
// Ambiguous or missing associations never select another manager's document.
internal static class ReplayAttachmentRouting
{
    internal static bool RequiresAttachment(ScriptedInput entry) =>
        entry.Kind == "question" && entry.Content is not null &&
        System.Text.RegularExpressions.Regex.IsMatch(entry.Content, @"(?<![\p{L}\p{N}])پیوست(?![\p{L}\p{N}])");

    internal static ScriptedInput? FindAttachment(ScriptedInput question, IReadOnlyList<ScriptedInput> events)
    {
        if (!RequiresAttachment(question))
        {
            return null;
        }

        var matches = events.Where(entry => entry.Kind == "upload" && entry.Day == question.Day &&
            entry.ManagerId == question.ManagerId && entry.Attachment is not null).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static IEnumerable<ScriptedInput> Order(IReadOnlyList<ScriptedInput> events) =>
        events.OrderBy(entry => Math.Max(entry.Position, FindAttachment(entry, events)?.Position ?? entry.Position))
            .ThenBy(entry => entry.Position == (FindAttachment(entry, events)?.Position ?? entry.Position) ? 0 : 1)
            .ThenBy(entry => entry.Position);
}
