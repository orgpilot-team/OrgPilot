using System.Globalization;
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
    IReadOnlyList<IReadOnlyDictionary<string, JsonElement>>? Rows)
{
    [JsonPropertyName("definition_used_fa"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EvidenceNotes { get; init; }
}

// These use cases produce an answer only after the job or request handler has resolved a trusted question
// and scoped resource. The existing Evidence Service authorizes and executes reads and owns query receipts.
internal sealed class ScopedQuestionAnswerService(IManagerIdentityResolver identities, ScopedEvidenceService registered,
    AdHocEvidenceService adHoc)
{
    private static readonly PersianCalendar AnswerCalendar = new();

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

    internal static ScopedQuestionAnswer FromAuthorizedRead(string questionId, AuthenticatedManager actor, EvidenceRead read,
        IReadOnlyDictionary<string, ScopedReportDefinition>? definitions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(questionId);
        return read.Outcome switch
        {
            "available" when read.QueryId != Guid.Empty && read.Rows.Count > 0 =>
                new(questionId, actor.Id, "answered", DescribeAvailableRead(read, definitions),
                    read.Rows.Select(row => ProjectRow(row, read.QueryId)).ToArray()),
            "refused_out_of_scope" when read.Rows.Count == 0 =>
                new(questionId, actor.Id, "refused_out_of_scope", "دسترسی به داده‌های این پرسش در دامنهٔ شما مجاز نیست.", null),
            "data_unavailable" when read.Rows.Count == 0 => new(questionId, actor.Id, "data_unavailable",
                DescribeUnavailableRead(read), null),
            _ => throw new InvalidDataException("The evidence read cannot produce a validated question answer.")
        };
    }

    private static string DescribeAvailableRead(EvidenceRead read,
        IReadOnlyDictionary<string, ScopedReportDefinition>? definitions)
    {
        if (read.MetricQuestion is not { } metric)
            return "نتیجهٔ پرس‌وجو در جدول آمده است.";

        var dates = read.Rows.Select(row => DateOnly.TryParseExact(Field(row, "period"), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? (DateOnly?)date : null)
            .OfType<DateOnly>().Distinct().Order().ToArray();
        var series = read.Rows.GroupBy(row => (Measure: Field(row, "measure"), Source: Field(row, "source_query_id"),
            Dimension: Field(row, "dimension_type"), Member: Field(row, "dimension_value"))).ToArray();
        var interval = metric.Period is { } period ? $"در {Interval(period)}، " : "";
        var availability = dates.Length switch
        {
            > 1 => $"داده‌های مشاهده‌شده از {PersianDate(dates[0])} تا {PersianDate(dates[^1])} هستند.",
            1 => $"دادهٔ مشاهده‌شده برای تاریخ {PersianDate(dates[0])} است.",
            _ => "داده‌های مجاز در جدول آمده‌اند."
        };
        var samples = series
            .Where(group => group.Key.Measure is not null)
            .Select(group => group.Where(row => Number(row, "value") is not null)
                .OrderBy(row => Field(row, "period"), StringComparer.Ordinal).ToArray())
            .Where(points => points.Length != 0)
            .Take(3)
            .Select(points =>
            {
                var measure = Field(points[^1], "measure");
                var source = Field(points[^1], "source_query_id");
                var definition = source is not null && definitions is not null &&
                    definitions.TryGetValue(source, out var found) && found.KpiId == measure ? found : null;
                var name = definition?.Name ?? Field(points[^1], "label") ?? measure;
                if (Field(points[^1], "dimension_value") is { } member)
                {
                    name = $"{name} ({member})";
                }
                var first = Number(points[0], "value");
                var last = Number(points[^1], "value");
                var direction = last > first ? "افزایش یافته است" :
                    last < first ? "کاهش یافته است" : "بدون تغییر مانده است";
                var unit = definition?.Unit;
                var values = Field(points[0], "period") != Field(points[^1], "period")
                    ? $"«{name}» از {FormatMeasurement(first, unit)} به {FormatMeasurement(last, unit)} {direction}"
                    : $"«{name}» {FormatMeasurement(last, unit)} بوده است";
                if (metric.Period is { } range && Number(points[^1], "observations") is { } count &&
                    count < range.Through.DayNumber - range.From.DayNumber + 1)
                    values += $" ({Format(count)} روز دارای داده)";
                return values;
            }).ToArray();
        var examples = samples.Length == 0 ? "" : " " + string.Join("، ", samples) + ".";
        if (!metric.CompareTarget)
        {
            // When the observed endpoints match the requested period, state its dates only once.
            if (samples.Length > 0 && dates.Length > 0 && metric.Period is { } requested &&
                dates[0] == requested.From && dates[^1] == requested.Through)
            {
                return interval + string.Join("، ", samples) + "." + DescribeCutoff(metric);
            }
            return interval + availability + DescribeCutoff(metric) + examples;
        }

        if (metric.ComparableCount == 0)
        {
            return interval + "مقدار واقعی در دسترس است، اما برای این بازه مقدار واقعی و هدفِ ثبت‌شدهٔ " +
                "هم‌بازه‌ای پیدا نشد که بتوان فاصله را محاسبه کرد. " + availability + DescribeCutoff(metric) + examples;
        }

        var gaps = read.Rows.Where(row => Number(row, "target_shortfall") is > 0).ToArray();
        if (gaps.Length == 0)
            return interval + $"هر {metric.ComparableCount} شاخص قابل مقایسه به هدف رسیده‌اند.";

        var deviations = gaps.Take(5).Select(row =>
            $"«{Field(row, "label") ?? Field(row, "measure")}» با مقدار {Format(Number(row, "value"))} " +
            $"در برابر هدف {Format(Number(row, "target"))}، به اندازهٔ {Format(Number(row, "target_shortfall"))} از هدف عقب است");
        return interval + $"از {metric.ComparableCount} شاخص قابل مقایسه، {gaps.Length} شاخص به هدف نرسیده‌اند. " +
            string.Join("، ", deviations) + "." +
            (gaps.Length > 5 ? " فاصلهٔ سایر شاخص‌های قابل مقایسه در جدول آمده است." : "");
    }

    private static string DescribeUnavailableRead(EvidenceRead read)
    {
        if (read.MetricQuestion is { } metric)
        {
            var requested = metric.Period is { } period ? $"در {Interval(period)} " : "";
            return read.Reason switch
            {
                "target_period_unresolved" =>
                    "برای محاسبهٔ فاصله از هدف، روز یا تاریخ شروع و پایان بازه باید مشخص باشد.",
                "metric_read_too_broad" =>
                    "این پرس‌وجو از ظرفیت یک پاسخ بیشتر است. با مشخص کردن شاخص، بُعد یا بازهٔ کوچک‌تر می‌توان آن را بررسی کرد.",
                _ => $"{requested}دادهٔ مجازی برای شاخص‌های این پرسش پیدا نشد." + DescribeCutoff(metric)
            };
        }

        if (read.CalendarWeek is not { } week)
        {
            return "داده‌ای برای پاسخ به این پرسش در دسترس نیست.";
        }

        var from = PersianDate(week.From);
        var through = PersianDate(week.RequestedThrough);
        var interval = $"در بازهٔ {from} تا {through}";
        var cutoff = week.Through < week.RequestedThrough
            ? $" داده‌های نسخهٔ انتخاب‌شده تا تاریخ {PersianDate(week.Through)} هستند."
            : "";
        return read.Reason switch
        {
            "calendar_week_target_unregistered" =>
                $"{interval} برای شاخص‌های محدودهٔ شما هدف هفتگی هم‌بازه ثبت نشده است. " +
                "به همین دلیل نمی‌توان مشخص کرد کدام شاخص‌ها از هدف فاصله دارند." + cutoff,
            "calendar_week_data_unavailable" =>
                $"{interval} داده‌ای برای شاخص‌های محدودهٔ شما در دسترس نیست. " +
                "برای سنجش فاصله از هدف، مقدار واقعی شاخص در همین بازه لازم است." + cutoff,
            _ => $"{interval} دادهٔ لازم برای مقایسه با هدف هفتگی در دسترس نیست."
        };
    }

    private static string Interval(MetricQuestionPeriod period) =>
        period.From == period.Through
            ? $"تاریخ {PersianDate(period.From)}"
            : $"بازهٔ {PersianDate(period.From)} تا {PersianDate(period.Through)}";

    private static string DescribeCutoff(MetricQuestionRead metric) =>
        metric.Period is { } period && metric.Cutoff is { } cutoff && cutoff < period.Through
            ? $" داده‌های نسخهٔ انتخاب‌شده تا تاریخ {PersianDate(cutoff)} هستند."
            : "";

    private static string PersianDate(DateOnly date)
    {
        var day = date.ToDateTime(TimeOnly.MinValue);
        var display = day < AnswerCalendar.MinSupportedDateTime
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture,
                $"{AnswerCalendar.GetYear(day):D4}/{AnswerCalendar.GetMonth(day):D2}/{AnswerCalendar.GetDayOfMonth(day):D2}");
        return string.Concat(display.Select(character => character is >= '0' and <= '9'
            ? (char)('۰' + character - '0') : character));
    }

    private static string? Field(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static decimal? Number(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetDecimal(out var number) ? number : null;

    private static string Format(decimal? number) => number?.ToString("G29", CultureInfo.InvariantCulture) ?? "";

    private static string FormatMeasurement(decimal? number, string? unit) => unit switch
    {
        "%" => $"{Format(number)} درصد",
        null or "" => Format(number),
        _ => $"{Format(number)} {unit}"
    };

    internal static ScopedQuestionAnswer Clarification(string questionId, AuthenticatedManager actor, bool hasDocument,
        string? productQuestion = null) =>
        new(questionId, actor.Id, "clarification_requested", hasDocument
            ? "برای مقایسه با سند پیوست، تاریخ دقیق بازه‌ها و تعریف شاخص گزارش بیرونی را مشخص کنید."
            : IsOrderRecordQuestion(productQuestion)
                ? "دستیار در نسخهٔ فعلی فقط به شاخص‌ها و آمار تجمیعی سفارش‌ها دسترسی دارد؛ " +
                    "فهرست تک‌تک سفارش‌ها قابل ارائه نیست. می‌توانم شاخص تحویل به‌موقع را در آخرین روز دارای داده بررسی کنم."
                : "لطفاً مشخص کنید منظورتان کدام شاخص یا بازهٔ زمانی است.", null);

    // This only chooses an explanatory clarification message; it cannot grant record access,
    // select evidence, or turn a rejected route into an answered query.
    private static bool IsOrderRecordQuestion(string? question)
    {
        if (question is null)
        {
            return false;
        }

        var text = question.Replace('ي', 'ی').Replace('ك', 'ک').Replace('‌', ' ');
        return text.Contains("سفارش", StringComparison.Ordinal) &&
            new[] { "کدام سفارش", "چه سفارش", "فهرست سفارش", "لیست سفارش", "شناسه سفارش", "شماره سفارش",
                "فهرست تک تک سفارش", "لیست تک تک سفارش" }
                .Any(term => text.Contains(term, StringComparison.Ordinal)) &&
            !new[] { "تعداد", "درصد", "میانگین", "میانه", "به تفکیک" }
                .Any(term => text.Contains(term, StringComparison.Ordinal));
    }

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
