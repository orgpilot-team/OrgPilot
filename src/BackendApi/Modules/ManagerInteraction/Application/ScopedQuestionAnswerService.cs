using System.Text.Json;
using System.Text.Json.Serialization;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal sealed record ScopedQuestionAnswer(
    [property: JsonPropertyName("question_id")] string QuestionId,
    [property: JsonPropertyName("manager_id")] string ManagerId,
    [property: JsonPropertyName("answer_status")] string AnswerStatus,
    [property: JsonPropertyName("answer_fa")] string AnswerFa,
    [property: JsonPropertyName("rows"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<IReadOnlyDictionary<string, JsonElement>>? Rows);

// These use cases produce an answer only after the job or request handler has resolved a trusted question
// and scoped resource. The existing Evidence Service authorizes and executes reads and owns query receipts.
internal sealed class ScopedQuestionAnswerService(IManagerIdentityResolver identities, ScopedEvidenceService registered,
    AdHocEvidenceService adHoc)
{
    internal Task<ScopedQuestionAnswer?> AnswerRegisteredAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        EvidenceRequest scope, string questionId, CancellationToken cancellationToken) =>
        AnswerAsync(login, questionId, actor => registered.ReadForActorAsync(actor, snapshot, scope, cancellationToken),
            cancellationToken);

    internal Task<ScopedQuestionAnswer?> AnswerAdHocAsync(VerifiedLogin? login, EvidenceSnapshot snapshot,
        EvidenceRequest scope, string questionId, string sql, CancellationToken cancellationToken) =>
        AnswerAsync(login, questionId, actor => adHoc.ReadForActorAsync(actor, snapshot, scope, questionId, sql,
            cancellationToken), cancellationToken);

    private async Task<ScopedQuestionAnswer?> AnswerAsync(VerifiedLogin? login, string questionId,
        Func<AuthenticatedManager, Task<EvidenceRead>> read, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(questionId) || questionId.Length > 200)
        {
            throw new ArgumentException("A validated question reference is required.", nameof(questionId));
        }

        if (await identities.ResolveAsync(login, cancellationToken) is not { } actor)
        {
            return null;
        }

        var result = await read(actor);
        // Re-resolve before delivery. A changing identity binding cannot transfer a result to another manager.
        if (await identities.ResolveAsync(login, cancellationToken) != actor)
        {
            return null;
        }

        return FromAuthorizedRead(questionId, actor, result);
    }

    internal static ScopedQuestionAnswer FromAuthorizedRead(string questionId, AuthenticatedManager actor, EvidenceRead read)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(questionId);
        return read.Outcome switch
        {
            "available" when read.QueryId != Guid.Empty && read.Rows.Count > 0 =>
                new(questionId, actor.Id, "answered", "نتیجهٔ پرس‌وجو در جدول آمده است.",
                    read.Rows.Select(row => ProjectRow(row, read.QueryId)).ToArray()),
            "refused_out_of_scope" when read.Rows.Count == 0 =>
                new(questionId, actor.Id, "refused_out_of_scope", "دسترسی به داده‌های این پرسش در دامنهٔ شما مجاز نیست.", null),
            "data_unavailable" when read.Rows.Count == 0 => new(questionId, actor.Id, "data_unavailable",
                read.Reason switch
                {
                    "calendar_week_target_unregistered" =>
                        "برای شاخص‌های محدودهٔ شما، هدفی برای بازهٔ این هفته ثبت نشده است.",
                    "calendar_week_data_unavailable" =>
                        "برای شاخص‌های محدودهٔ شما، از ابتدای این هفته تا آخرین تاریخ معتبر داده‌ای در دسترس نیست.",
                    _ => "داده‌ای برای پاسخ به این پرسش در دسترس نیست."
                }, null),
            _ => throw new InvalidDataException("The evidence read cannot produce a validated question answer.")
        };
    }

    internal static ScopedQuestionAnswer Clarification(string questionId, AuthenticatedManager actor, bool hasDocument) =>
        new(questionId, actor.Id, "clarification_requested", hasDocument
            ? "برای مقایسه با سند پیوست، تاریخ دقیق بازه‌ها و تعریف شاخص گزارش بیرونی را مشخص کنید."
            : "لطفاً مشخص کنید منظورتان کدام شاخص یا بازهٔ زمانی است.", null);

    internal static ScopedQuestionAnswer FromDocumentRead(string questionId, AuthenticatedManager actor, EvidenceRead read)
    {
        var answer = FromAuthorizedRead(questionId, actor, read);
        return answer.AnswerStatus == "answered"
            ? answer with
            {
                AnswerFa = "جدول شامل نتایج مجاز داشبورد است. برای اثبات اختلاف با سند بیرونی، " +
                    "بازه‌ها و تعریف شاخص هر دو منبع باید همسان‌سازی شوند؛ علت اختلاف هنوز تأیید نشده است."
            }
            : answer;
    }

    private static IReadOnlyDictionary<string, JsonElement> ProjectRow(JsonElement row, Guid queryId)
    {
        if (row.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("An authorized question result row must be an object.");
        }

        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in row.EnumerateObject())
        {
            if (property.Name is "query_id" or "sql" ||
                property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Undefined ||
                !result.TryAdd(property.Name, property.Value.Clone()))
            {
                throw new InvalidDataException("The query row contains an invalid or reserved column.");
            }
        }

        result.Add("query_id", JsonSerializer.SerializeToElement(queryId));
        return result;
    }
}
