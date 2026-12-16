using System.Text.Json;
using OrgPilot.ChartPresentation.Building;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;
using System.Globalization;

using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.ManagerInteraction;

internal static class WeeklyReview
{
    internal static bool RequestsSales(string text) =>
        !ContainsAny(text, "به‌جز فروش", "به جز فروش", "بدون فروش", "غیر از فروش", "به‌جز واحد فروش", "بدون واحد فروش") &&
        ContainsAny(text, "درآمد", "واحد فروش", "تیم فروش", "فروش سازمانی", "sales", "U_SAL", "درامد");

    internal static bool RequestsInterfaceAction(string text) =>
        ContainsAny(text, "حالت روشن", "حالت تاریک", "حالت تیره", "پوسته", "تم را", "تم رو", "رنگ صفحه",
            "پنل را", "پنل رو", "صفحه را", "صفحه رو", "تصمیم را ثبت", "تصمیم رو ثبت");

    internal static bool AppliesTo(string text) =>
        RequestsInterfaceAction(text) || !text.Any(char.IsDigit) &&
        !ContainsAny(text, "امروز", "دیروز", "ماه", "آخرین روز", "این هفته", "هفته جاری", "هفتهٔ جاری", "پارسال") &&
        ContainsAny(text, "عملکرد", "وضعیت", "وضعيت", "هفته", "تیم", "سازمان", "مشکل", "مسئله", "مساله",
            "چرا", "علت", "دلیل", "پیشنهاد", "اقدام", "راهکار", "تصمیم", "حل", "چه کار", "چکار", "اولویت",
            "مهم", "ضعیف", "بحران", "مقایسه", "ریسک", "گلوگاه", "فاصله", "انحراف", "نرسید", "هدف", "تم ", "حالت تاریک", "حالت روشن", "تنظیمات", "پنل", "رنگ", "صفحه", "باز کن", "ببند", "ثبت کن", "فعلی", "افت", "چطور", "چگونه");

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));

    private sealed record Series(string Label, decimal Target, int Direction, AuthorizedReportMetric[] Days)
    {
        internal int Misses => Days.Count(x => (x.Value - Target) * Direction < 0);
        internal AuthorizedReportMetric Worst => Days.MinBy(x => x.Value * Direction)!;
    }

    internal static async Task<ScopedQuestionAnswer> DescribeAsync(ScopedQuestionAnswer answer, string tool, string question,
        AuthenticatedManager actor, EvidenceProjection projection, EvidenceRequest request, DateOnly morning,
        AccessPolicy policy, IQuestionEvidencePort query, ReportEvidenceService evidence, AgentJobFence fence,
        CancellationToken token)
    {
        var end = CalendarWeekSelection.StartOfWeek(morning).AddDays(-1);
        var start = end.AddDays(-6);
        var executive = request.ScopeId == "ORG";

        var sources = new List<Metric>();
        async Task<AuthorizedReportMetric[]?> Read(string scope, string measure, int days, string label)
        {
            var result = await evidence.ReadRegisteredMetricsForActorAsync(actor, projection.Snapshot,
                new(scope, [measure], end.AddDays(1-days), end, null, null, days), fence, token);
            var points = result.Rows.Select(x => x.Metric).OrderBy(x => x.Period).ToArray();
            if (result.Outcome != "available" || result.Truncated || points.Length != days ||
                points.Where((x, i) => x.ScopeId != scope || x.KpiId != measure || x.DimensionType is not null ||
                    x.Period != end.AddDays(1-days+i)).Any()) return null;

            if (points.Any(x => x.Unit != points[0].Unit || x.DefinitionId != points[0].DefinitionId)) return null;
            sources.Add(new(scope, measure, label, points[0].Unit, result.QueryId.ToString()!, points[0].DefinitionId,
                null, null, points.Select(x => new Day(x.Period, Number(x.Value), x.Id, x.QueryId, null)).ToArray()));
            return points;
        }

        var metrics = executive
            ? new[] { ("ORG", "K_ORG_FRT_MED", "میانهٔ زمان پاسخ اول"), ("ORG", "K_ORG_ONTIME", "تحویل به‌موقع"),
                      ("ORG", "K_ORG_CSAT", "رضایت مشتری") }
            : new[] { ("T_RSP", "K_RSP_FRT_2H_PCT", "تیم پاسخ‌گویی · پاسخ در دو ساعت"),
                      ("T_CMP", "K_CMP_RES_48H_PCT", "تیم شکایات · حل در ۴۸ ساعت") };
        var series = new List<Series>();
        foreach (var (scope, measure, label) in metrics)
        {
            if (policy.Authorize(actor, projection, request with { ScopeId = scope, Measure = measure }) is not { } grant ||
                await Read(scope, measure, 7, label) is not { } points ||
                await query.ReadReportDefinitionAsync(grant, points[0].QueryId, token) is not { Target: { } target } definition ||
                definition.KpiId != measure || definition.ScopeId != scope || definition.Direction is not (1 or -1) ||
                points.Any(x => x.DefinitionId != definition.DefinitionId))
                return answer with { AnswerFa = $"داده یا هدف روزانهٔ {label} کامل نیست. امکان مقایسهٔ هفتگی نیست." };
            sources[^1] = sources[^1] with
            {
                Target = Number(target), Direction = definition.Direction,
                Days = sources[^1].Days.Select((d, i) => d with
                {
                    Met = (points[i].Value - target) * definition.Direction >= 0
                }).ToArray()
            };
            series.Add(new(label, target, definition.Direction, points));
        }

        // Resolve explicit wording only within an already approved analytical read.
        if (tool is not ("diagnose_gap" or "recommend_gap"))
        {
            if (ContainsAny(question, "چرا", "علت", "دلیل")) tool = "diagnose";
            else if (ContainsAny(question, "پیشنهاد", "اقدام", "راهکار")) tool = "recommend";
            else if (ContainsAny(question, "تعداد روز", "چند روز", "بیشترین روز")) tool = "overview";
            else if (ContainsAny(question, "فاصله", "انحراف")) tool = "gap";
        }
        var byGap = tool is "diagnose_gap" or "recommend_gap" or "gap";
        if (tool is "diagnose_gap" or "recommend_gap") tool = tool.Split('_')[0];
        var gaps = series.Where(x => x.Target > 0).Select(x => (Item: x,
            Gap: Math.Max(0, (x.Target - x.Worst.Value) * x.Direction * 100 / x.Target))).ToArray();
        var issue = byGap && gaps.Length > 0 ? gaps.MaxBy(x => x.Gap).Item : series.MaxBy(x => x.Misses)!;
        var lines = new List<string>();
        var title = executive ? "عملکرد سازمان" : "فقط واحد پشتیبانی · در محدودهٔ دسترسی شما";
        var focus = issue.Worst.KpiId;
        if (byGap && tool != "gap") title += " · فاصلهٔ نسبی از هدف";
        if (tool == "gap")
        {
            title += " · فاصلهٔ نسبی از هدف";

            foreach (var (item, gap) in gaps.OrderByDescending(x => x.Gap))
                lines.Add($"{item.Label} · {Fa(decimal.Round(gap, 2))}٪");
            lines.Add("مبنای مقایسه، بیشترین فاصلهٔ نامطلوب روزانه تقسیم بر هدف مثبت همان شاخص است. این درصد اهمیت تجاری را نشان نمی‌دهد.");
            if (gaps.Length == 0) lines.Add("هدف مثبت برای محاسبهٔ فاصله در دسترس نیست.");
        }
        else if (tool == "overview")
        {
            title += " · تحقق هدف‌های روزانه";
            if (issue.Misses == 0) lines.Add("همهٔ شاخص‌های بررسی‌شده هر روز به هدف رسیدند.");
            else
            {
                var leaders = string.Join(" و ", series.Where(x => x.Misses == issue.Misses).Select(x => x.Label));
                lines.Add($"{leaders} با {Fa(issue.Misses)} روز خارج از هدف، بیشترین تعداد روزهای ناموفق را داشت.");
                lines.Add($"بدترین مقدار {issue.Label} در {Date(issue.Worst.Period)} معادل {Fa(issue.Worst.Value)} {Unit(issue.Worst.Unit)} بود.");
            }
            if (!executive) lines.Add("معیار دو تیم متفاوت است. فقط تعداد روزهای تحقق هدف هر تیم را مقایسه کنید.");
        }
        else if (issue != series[0] || issue.Misses == 0)
        {
            lines.Add($"برای {issue.Label} شواهد کافی برای توضیح علت یا پیشنهاد اقدام مشخص ندارم.");
        }
        else if (tool == "recommend")
        {
            title += " · اقدام پیشنهادی برای پاسخ اول";
            lines.Add("مدیر پشتیبانی ساعت‌های شلوغ را مشخص کند. اگر صف تشکیل می‌شود، برای کاهش انتظار در همان ساعت‌ها یک نفر را به پاسخ اول اختصاص دهد.");
            lines.Add($"معیار موفقیت در هفتهٔ بعد، کمتر از {Fa(issue.Misses)} روز خارج از هدف {Fa(issue.Target)} {Unit(issue.Worst.Unit)} است.");
            lines.Add("صف شکایات را هم پایش کنید تا این جابه‌جایی، رسیدگی به شکایت‌ها را عقب نیندازد.");
        }
        else
        {
            title += executive ? " · بررسی تأخیر در پاسخ اول" : " · بررسی تأخیر تیم پاسخ‌گویی";
            var scope = executive ? "U_SUP" : "T_RSP";
            var volume = await Read(scope, executive ? "K_SUP_TICKETS" : "K_RSP_TICKETS", 14, "تیکت‌های جدید");
            var timing = await Read(scope, executive ? "K_SUP_FRT_MED" : "K_RSP_FRT_MED", 7, "میانهٔ زمان پاسخ اول");
            if (volume is not null && timing is not null)
            {
                var previous = volume.Take(7).Sum(x => x.Value);
                var current = volume.Skip(7).Sum(x => x.Value);
                var day = issue.Worst.Period;
                var unit = executive ? "واحد پشتیبانی" : "تیم پاسخ‌گویی";
                lines.Add($"تیکت‌های جدید {unit} از {Fa(previous)} در هفتهٔ قبل به {Fa(current)} رسید.");
                lines.Add($"در {Date(day)}، {Fa(volume.Single(x => x.Period == day).Value)} تیکت ثبت شد و میانهٔ پاسخ اول {Fa(timing.Single(x => x.Period == day).Value)} ساعت بود.");
                if (executive) lines.Add("ورودی واحد شامل شکایات هم هست، اما زمان پاسخ فقط به خط اول مربوط است.");
                lines.Add((current > previous ? "فشار بیشتر ورودی ممکن است مؤثر باشد. " : "") +
                    "برای تعیین علت، توزیع ساعتی ورودی و ظرفیت شیفت‌ها را بررسی کنید. این اعداد علت را ثابت نمی‌کنند.");
            }
            else lines.Add("دادهٔ کافی برای مقایسهٔ بار ورودی ندارم.");
        }
        return answer with
        {
            AnswerFa = string.Join("\n", new[] { title, $"{Date(start)} تا {Date(end)}" }.Concat(lines)),
            EvidenceNotes = JsonSerializer.Serialize(new Review(tool, focus, sources.ToArray()), JsonSerializerOptions.Web)
        };
    }

    private static string Unit(string unit) => unit == "%" ? "درصد" : unit;
    private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static string Fa(decimal value) => string.Concat(Number(value).Select(c => c == '.' ? '٫' : (char)('۰' + c - '0')));
    private static string Date(DateOnly day)
    {
        var calendar = new PersianCalendar();
        var date = day.ToDateTime(TimeOnly.MinValue);
        return $"{Fa(calendar.GetDayOfMonth(date))} {CultureInfo.GetCultureInfo("fa-IR").DateTimeFormat.GetMonthName(calendar.GetMonth(date))} {Fa(calendar.GetYear(date))}";
    }

    internal sealed record Day(DateOnly Date, string Value, string Id, string Source, bool? Met);
    internal sealed record Metric(string Scope, string Measure, string Label, string Unit, string Receipt,
        string Definition, string? Target, int? Direction, Day[] Days)
    {
        public int? Successes => Target is null ? null : Days.Count(x => x.Met == true);
    }
    internal sealed record Review(string Tool, string Focus, Metric[] Metrics);

    internal static Review? Evidence(JsonElement answer)
    {
        if (!answer.TryGetProperty("definition_used_fa", out var notes) ||
            notes.GetString() is not { } json || !json.StartsWith("{\"tool\":", StringComparison.Ordinal)) return null;
        return JsonSerializer.Deserialize<Review>(json, JsonSerializerOptions.Web);
    }

    internal static ChartBundle? Charts(Review review, ChartSource source, ChartPolicy policy)
    {
        if (review.Tool is not ("overview" or "gap")) return null;
        var charts = new List<ChartSpec>();
        foreach (var m in review.Metrics.Where(x => x.Measure == review.Focus || source.ScopeRef == "U_SUP"))
        {
            if (m.Target is null || m.Days.Length != 7) continue;
            ChartLineage Link(string id) => new(m.Receipt, id, source.ScopeRef, source.SnapshotId, source.Version, m.Measure);
            static string Key(Day d) => d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var target = new ChartTarget("target", m.Direction == 1 ? "هدف · حداقل" : "هدف · حداکثر",
                decimal.Parse(m.Target, CultureInfo.InvariantCulture), Unit(m.Unit), Link(m.Definition));
            // ChartSpec scopeRef is the authorized request scope. The receipt and chart ID identify the measured team.
            var evidence = new ChartEvidence($"{m.Scope}-{m.Measure}", source, m.Measure, m.Label, new(Unit(m.Unit)),
                ChartResultShape.TimeSeries, [.. m.Days.Select((d, i) => new ChartCategory(Key(d), Key(d), i))],
                [new("actual", "عملکرد روزانه", 0, Unit(m.Unit), [.. m.Days.Select(d =>
                    new ChartPointInput(Key(d), decimal.Parse(d.Value, CultureInfo.InvariantCulture), Link(d.Id)))])], target);
            if (ChartSpecBuilder.Build(new("line", m.Measure, IncludeTarget: true), evidence, policy).Chart is { } chart)
                charts.Add(chart);
        }
        return charts.Count == 0 ? null : new(policy, [.. charts], []);
    }
}
