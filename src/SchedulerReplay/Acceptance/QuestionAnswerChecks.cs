using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackendApi.Modules.PublicationDelivery;
using OrgPilot.BackendApi.Modules.RunControl;
using OrgPilot.Foundation.Archive;
using OrgPilot.ChartPresentation.Contracts;
using OrgPilot.ChartPresentation.Validation;

namespace OrgPilot.Acceptance;

internal static class QuestionAnswerChecks
{
    internal static void Run(string dataDirectory)
    {
        var passed = 0;
        var actor = new AuthenticatedManager("manager-A");
        var query = Guid.NewGuid();
        using var evidence = JsonDocument.Parse("""{"measure":"KPI","value":17.125,"source_query_id":"registered-source"}""");
        var answer = ScopedQuestionAnswerService.FromAuthorizedRead("Q07", actor,
            new(query, "available", [evidence.RootElement]));
        var output = JsonSerializer.SerializeToElement(answer);
        var row = output.GetProperty("rows")[0];
        Check(new SubmissionSchemas(dataDirectory).IsValid("qa_answer_schema.json", output) &&
            output.GetProperty("answer_status").GetString() == "answered" &&
            row.GetProperty("query_id").GetGuid() == query && row.GetProperty("value").GetDecimal() == 17.125m &&
            row.GetProperty("source_query_id").GetString() == "registered-source" &&
            !output.TryGetProperty("sql", out _), "QA preserves exact query values and lineage in the formal schema");

        var days = Enumerable.Range(1, 7).Select(i => new WeeklyReview.Day(new DateOnly(2026, 9, i),
            i == 1 ? "2.35" : "2", $"point-{i}", $"source-{i}", i != 1)).ToArray();
        var metric = new WeeklyReview.Metric("T_RSP", "response", "Response", "hours", query.ToString(),
            "definition", "2", -1, days);
        var review = new WeeklyReview.Review("overview", metric.Measure, [metric]);
        var owner = new ChartSource("answer", "Q07", "v1", "U_SUP", "snapshot");
        var weeklyChart = WeeklyReview.Charts(review, owner, new())?.Charts.Single();
        Check(metric.Successes == 6 && weeklyChart?.TargetLine?.Value == 2 &&
            weeklyChart.Series.Single().Points[0].Value == 2.35m &&
            weeklyChart.Series.Single().Points.All(p => p.Lineage.QueryId == query.ToString()) &&
            weeklyChart.Categories.Last().Id == "2026-09-07", "Weekly chart retains dates, target and daily receipt");
        Check(WeeklyReview.Charts(review with { Tool = "recommend" }, owner, new()) is null &&
            WeeklyReview.Charts(review with { Metrics = [metric with { Days = days[..6] }] }, owner, new()) is null,
            "No weekly trend for advice or incomplete data");

        using var delivery = JsonDocument.Parse("""
            [{"measure":"KPI","period":"2026-09-20","value":97.6,"source_query_id":"delivery-source"},
             {"measure":"KPI","period":"2026-09-21","value":97.3,"source_query_id":"delivery-source"}]
            """);
        var firstDay = new DateOnly(2026, 9, 20);
        var lastDay = firstDay.AddDays(1);
        var deliveryDefinitions = new Dictionary<string, ScopedReportDefinition>
        {
            ["delivery-source"] = new("delivery-definition", "KPI", "ORG", "تحویل به‌موقع", "%",
                1, "threshold", null, null, null, 1, [])
        };
        var deliveryRows = delivery.RootElement.EnumerateArray().ToArray();
        var singleRead = new EvidenceRead(query, "available", [deliveryRows[1]])
        {
            MetricQuestion = new(new(lastDay, lastDay), lastDay, false, 0, false)
        };
        var single = ScopedQuestionAnswerService.FromAuthorizedRead("single", actor, singleRead, deliveryDefinitions);
        Check(single.AnswerFa == "در تاریخ ۱۴۰۵/۰۶/۳۰، «تحویل به‌موقع» 97.3 درصد بوده است." &&
            single.Rows?.Single()["value"].GetDecimal() == 97.3m,
            "A dated metric answer uses its verified name and unit, without repeating the date");
        var comparison = ScopedQuestionAnswerService.FromAuthorizedRead("comparison", actor,
            new EvidenceRead(query, "available", deliveryRows)
            {
                MetricQuestion = new(new(firstDay, lastDay), lastDay, false, 0, false)
            }, deliveryDefinitions);
        Check(comparison.AnswerFa.Contains("از 97.6 درصد به 97.3 درصد کاهش یافته است", StringComparison.Ordinal) &&
            comparison.Rows?.Count == 2 &&
            !comparison.AnswerFa.Contains("داده‌های مشاهده‌شده", StringComparison.Ordinal),
            "A metric follow-up explains the direction without repeating observed dates or changing values");
        Check(ScopedQuestionAnswerService.FromAuthorizedRead("fallback", actor, singleRead).AnswerFa
            .Contains("«KPI» 97.3", StringComparison.Ordinal),
            "A missing verified definition retains the numeric answer without inventing a unit");

        foreach (var state in new[] { "data_unavailable", "refused_out_of_scope" })
        {
            var empty = ScopedQuestionAnswerService.FromAuthorizedRead("Q07", actor, new(query, state, []));
            Check(empty.AnswerStatus == state && !JsonSerializer.SerializeToElement(empty).TryGetProperty("rows", out _),
                "Non-answer state remains distinct without evidence rows: " + state);
        }

        var recordClarification = ScopedQuestionAnswerService.Clarification("record-list", actor, hasDocument: false,
            productQuestion: "کدام سفارش‌ها تا الان بیشتر از حد انتظار تأخیر داشته‌اند؟");
        Check(recordClarification is { AnswerStatus: "clarification_requested", Rows: null } &&
            recordClarification.AnswerFa.Contains("فهرست تک‌تک سفارش‌ها قابل ارائه نیست", StringComparison.Ordinal),
            "Record-level order questions explain the current aggregate-only projection instead of asking for dates");
        var aggregateClarification = ScopedQuestionAnswerService.Clarification("aggregate", actor, hasDocument: false,
            productQuestion: "تعداد سفارش‌ها به تفکیک شهر چقدر است؟");
        Check(aggregateClarification.AnswerFa.Contains("کدام شاخص یا بازه", StringComparison.Ordinal),
            "Aggregate questions retain the existing clarification behavior");

        var clarification = ScopedQuestionAnswerService.Clarification("Q09", actor, hasDocument: true);
        var documentAnswer = ScopedQuestionAnswerService.FromDocumentRead("Q09", actor,
            new(query, "available", [evidence.RootElement]));
        Check(clarification is { AnswerStatus: "clarification_requested", Rows: null } &&
            clarification.AnswerFa.Contains("تعریف شاخص", StringComparison.Ordinal) &&
            documentAnswer.AnswerFa.Contains("علت اختلاف هنوز تأیید نشده است", StringComparison.Ordinal) &&
            documentAnswer.Rows?.Single()["query_id"].GetGuid() == query,
            "Document clarification asks for comparable inputs and the scoped answer preserves lineage without claiming cause");

        var saturday = new DateOnly(2026, 12, 12);
        var monday = saturday.AddDays(2);
        var previousFriday = saturday.AddDays(-1);
        Check(CalendarWeekTargetQuestion.ResolveAnchor("کدام شاخص‌ها از هدف این هفته فاصله دارند؟", monday) == monday &&
            CalendarWeekTargetQuestion.ResolveAnchor("تحقق هدف‌های هفتهٔ جاری چطور بوده؟", monday) == monday &&
            CalendarWeekTargetQuestion.ResolveAnchor("کدام شاخص‌ها از هدف هفته پیش فاصله دارند؟", monday) is null &&
            CalendarWeekTargetQuestion.ResolveAnchor("انحراف از هدف سه هفتهٔ گذشته چقدر بود؟", saturday) is null &&
            CalendarWeekTargetQuestion.ResolveAnchor("این هفته چند سفارش ثبت شد؟", monday) is null &&
            CalendarWeekTargetQuestion.ResolveAnchor("هدف این هفته و هفتهٔ پیش را مقایسه کن", monday) is null,
            "The specialized Tehran route pins only a single current week and leaves other dates to the general route");
        Check(CalendarWeekSelection.At(saturday, saturday.AddDays(-1)) == new CalendarWeekSelection(saturday,
                previousFriday, saturday) &&
            CalendarWeekSelection.At(monday, saturday.AddDays(1)) ==
                new CalendarWeekSelection(saturday, saturday.AddDays(1), monday) &&
            CalendarWeekSelection.At(previousFriday, monday) ==
                new CalendarWeekSelection(saturday.AddDays(-7), previousFriday, previousFriday),
            "The selected week starts on Saturday and evidence cannot extend beyond the requested interval or cutoff");
        Check(ExplicitQuestionPeriod.Resolve("کدام شاخص‌ها از هدف هفته پیش فاصله دارند؟", saturday) is
                { From: var weekStart, Through: var weekEnd } && weekStart == saturday.AddDays(-7) &&
            weekEnd == previousFriday &&
            ExplicitQuestionPeriod.Resolve("از هدف سه هفتهٔ گذشته چقدر فاصله داشتیم؟", saturday) is null &&
            ExplicitQuestionPeriod.Resolve("هدف هفته پیش رو چقدر است؟", saturday) is null &&
            ExplicitQuestionPeriod.Resolve("از 2026-12-10 تا 2026-12-02", saturday) is null,
            "The deterministic preflight accepts one unambiguous date interval and does not widen or reverse it");

        using var forged = JsonDocument.Parse("""{"query_id":"fake","value":300}""");
        Check(IsRejected(new(query, "refused_out_of_scope", [evidence.RootElement])) &&
            IsRejected(new(query, "execution_failed", [])) &&
            IsRejected(new(Guid.Empty, "available", [evidence.RootElement])) &&
            IsRejected(new(query, "available", [forged.RootElement])),
            "Failed execution, leaked rows and fake query IDs never produce a QA response");

        const string modelSql = "SELECT measure,value FROM metrics";
        var completion = JsonSerializer.Serialize(new { kind = "adhoc", sql = modelSql });
        var candidate = JsonSerializer.Serialize(new { kind = "adhoc", sql = modelSql, model_call_id = Guid.NewGuid() });
        Check(QuestionCandidateRules.Parse("registered", """{"kind":"registered"}""", null)?.Kind == "registered" &&
            QuestionCandidateRules.Parse("registered", """{"kind":"registered","value":999}""", null) is null,
            "Registered question routes cannot supply fabricated evidence");
        Check(QuestionCandidateRules.Parse("adhoc", candidate, completion)?.Sql == modelSql &&
            QuestionCandidateRules.Parse("adhoc", candidate, null) is null &&
            QuestionCandidateRules.Parse("adhoc", candidate, """{"kind":"adhoc","sql":"SELECT value FROM metrics"}""") is null,
            "Ad-hoc routes must match the persisted model completion");
        Check(QuestionCandidateRules.Parse("refused", """{"kind":"registered"}""", null) is null &&
            QuestionCandidateRules.Parse("adhoc", """{"kind":"adhoc","kind":"clarification","sql":null}""", completion) is null,
            "Question routes cannot override authorization or contain ambiguous fields");

        var chartProposal = new { type = "line", measure_ref = "KPI", grouping = "date" };
        var proposedCompletion = JsonSerializer.Serialize(new { kind = "adhoc", sql = modelSql, chart_intent = chartProposal });
        var proposedCandidate = JsonSerializer.Serialize(new
        {
            kind = "adhoc", sql = modelSql, model_call_id = Guid.NewGuid(), chart_intent = chartProposal
        });
        Check(QuestionCandidateRules.Parse("adhoc", proposedCandidate, proposedCompletion)?.ProposedChart ==
            new ChartIntent("line", "KPI", Grouping: "date"),
            "Model chart intent matches the persisted completion without providing values.");
        var forgedProposal = JsonSerializer.Serialize(new
        {
            kind = "adhoc", sql = modelSql, model_call_id = Guid.NewGuid(),
            chart_intent = new { type = "line", measure_ref = "other", grouping = "date" }
        });
        Check(QuestionCandidateRules.Parse("adhoc", forgedProposal, proposedCompletion) is
            { Sql: modelSql, ProposedChart: null }, "Changed optional chart intent is withheld without losing the query.");
        var valueProposal = JsonSerializer.Serialize(new
        {
            kind = "adhoc", sql = modelSql, chart_intent = new { type = "line", measure_ref = "KPI", value = 999 }
        });
        var valueCandidate = JsonSerializer.Serialize(new
        {
            kind = "adhoc", sql = modelSql, model_call_id = Guid.NewGuid(),
            chart_intent = new { type = "line", measure_ref = "KPI", value = 999 }
        });
        Check(QuestionCandidateRules.Parse("adhoc", valueCandidate, valueProposal) is
            { Sql: modelSql, ProposedChart: null }, "Model chart values are never admitted as intent.");

        using var chartRows = JsonDocument.Parse("""
            [{"scope_id":"unit","period":"2026-10-10","measure":"KPI","value":9007199254740993.125,"source_query_id":"source"},
             {"scope_id":"unit","period":"2026-10-09","measure":"KPI","value":null,"source_query_id":"source"}]
            """);
        var chartAnswer = ScopedQuestionAnswerService.FromAuthorizedRead("Q07", actor,
            new(query, "available", chartRows.RootElement.EnumerateArray().ToArray()));
        var chartSource = new ChartSource("answer", "Q07", "job/answer", "unit", "snapshot");
        var chartIntent = new ChartIntent("line", "KPI", Grouping: "date");
        var definition = new ScopedReportDefinition("definition", "KPI", "unit", "شاخص", "IRR",
            1, "threshold", null, null, null, 3, []);
        var definitions = new Dictionary<string, ScopedReportDefinition> { ["source"] = definition };
        var chartPolicy = new ChartPolicy();
        var cutoff = new DateOnly(2026, 10, 10);
        var chart = QuestionChartProjection.Build(chartIntent, chartSource, chartAnswer, query, definitions, cutoff, chartPolicy).Chart;
        Check(chart is not null && chart.Series[0].Points.Select(p => p.Value)
                .SequenceEqual(new decimal?[] { null, 9007199254740993.125m }) &&
            chart.Series[0].Points.All(p => p.Lineage.QueryId == query.ToString() && p.Lineage.EvidenceRef == "source"),
            "Interactive chart preserves exact values, missing points, receipt and source lineage.");
        Check(QuestionChartProjection.Build(chartIntent, chartSource, chartAnswer, Guid.NewGuid(), definitions,
            cutoff, chartPolicy).Code == "invalid_lineage", "Unrelated query receipt cannot generate a chart.");
        Check(QuestionChartProjection.Build(chartIntent, chartSource with { ScopeRef = "other" }, chartAnswer, query,
            definitions, cutoff, chartPolicy).Code == "invalid_lineage", "Cross-scope chart is refused.");
        Check(QuestionChartProjection.Build(chartIntent with { Type = "donut" }, chartSource, chartAnswer, query,
            definitions, cutoff, chartPolicy).Code == "incompatible_shape", "An unproven whole is not manufactured.");
        Check(QuestionChartProjection.Build(chartIntent, chartSource, chartAnswer, query,
            definitions, cutoff.AddDays(-1), chartPolicy).Code == "invalid_lineage", "Future points beyond cutoff are refused.");
        Check(QuestionChartProjection.Build(chartIntent, chartSource, chartAnswer, query,
            definitions, cutoff, chartPolicy with { MaxPointsPerSeries = 1 }).Code == "chart_limit",
            "Oversized interactive chart is not silently truncated.");
        Check(new SubmissionSchemas(dataDirectory).IsValid("qa_answer_schema.json",
            JsonSerializer.SerializeToElement(chartAnswer)), "The optional chart does not change formal QA.");

        var day = new DateOnly(2026, 10, 10);
        var question = new ScriptedInput("question", 80, day, "manager-A", "question", 0,
            "چرا فروش گزارش پیوست با داشبورد فرق دارد؟");
        var unrelated = new ScriptedInput("unrelated", 80, day, "manager-B", "upload", 1,
            "other", new ArchiveReference(new string('a', 64), 10), "uploads/other.csv");
        var attachment = unrelated with { Id = "attachment", ManagerId = "manager-A", Position = 2 };
        ScriptedInput[] events = [question, unrelated, attachment];
        Check(ReplayAttachmentRouting.FindAttachment(question, events) == attachment &&
            ReplayAttachmentRouting.Order(events).Select(entry => entry.Id)
                .SequenceEqual(new[] { "unrelated", "attachment", "question" }),
            "A question waits for its same-day, same-manager attachment even when listed first");
        Check(ReplayAttachmentRouting.FindAttachment(question, [question, unrelated]) is null &&
            ReplayAttachmentRouting.FindAttachment(question,
                [question, attachment, attachment with { Id = "second" }]) is null &&
            ReplayAttachmentRouting.FindAttachment(question,
                [question, attachment with { Day = 81 }]) is null &&
            ReplayAttachmentRouting.FindAttachment(question with { Content = "فروش دیروز چقدر بود؟" }, events) is null,
            "Attachment resolution rejects unrelated, future, ambiguous and unrequested documents");

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        bool IsRejected(EvidenceRead read)
        {
            try
            {
                _ = ScopedQuestionAnswerService.FromAuthorizedRead("Q07", actor, read);
                return false;
            }
            catch (InvalidDataException)
            {
                return true;
            }
        }

        void Check(bool result, string name)
        {
            if (!result)
            {
                throw new InvalidDataException("Question answer check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }
}
