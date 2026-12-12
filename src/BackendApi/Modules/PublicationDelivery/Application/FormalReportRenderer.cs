using System.Globalization;
using System.Text.Json;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record SelectedReportOption(string ItemId, string BlockId, string OptionId);

internal sealed record RenderedReport(string Payload, IReadOnlyList<SelectedReportOption> SelectedOptions);

internal static class FormalReportRenderer
{
    internal static RenderedReport Render(PreparedWriterInput projection, string? narration)
    {
        using var input = JsonDocument.Parse(projection.InputJson);
        using var writer = narration is null ? null : JsonDocument.Parse(narration);
        JsonElement? prose = writer is not null && ReportLocalRules.CheckWriter(projection.InputJson, narration!).Count == 0
            ? writer.RootElement
            : null;
        var report = input.RootElement.GetProperty("report_context");
        var blocks = input.RootElement.GetProperty("validated_insights").EnumerateArray().ToArray();
        var numbers = projection.Metrics.ToDictionary(number => number.Id, StringComparer.Ordinal);
        var itemProse = prose?.GetProperty("item_narratives").EnumerateArray()
            .ToDictionary(item => Text(item, "item_id")!, StringComparer.Ordinal) ?? [];
        var selectedOptions = new List<SelectedReportOption>();
        var briefLines = new List<string>
        {
            prose is { } approved
                ? RenderNumbers(Text(approved, "summary_fa")!)
                : "گزارش روزانه بر اساس داده‌های تأییدشده تهیه شده است."
        };
        if (report.GetProperty("health_summary") is { ValueKind: JsonValueKind.Object } health)
        {
            briefLines.Add(RenderNumbers(prose is { } accepted && Text(accepted, "health_summary_fa") is { } narrative
                ? narrative : Text(health, "detail_fa")!));
        }
        var items = report.GetProperty("items").EnumerateArray().Select(item =>
        {
            var id = Text(item, "item_id")!;
            var related = blocks.Where(block => block.GetProperty("related_item_ids").EnumerateArray()
                .Any(reference => reference.GetString() == id)).ToArray();
            var acceptedCauses = related.SelectMany(block => block.GetProperty("analysis_output")
                .GetProperty("probable_causes").EnumerateArray()).Select(cause => new
            {
                text_fa = RenderNumbers(Text(cause, "text_fa")!),
                confidence = cause.GetProperty("confidence").GetDecimal()
            }).ToArray();

            var eligible = item.GetProperty("narrative_eligible").GetBoolean();
            var narrative = itemProse.GetValueOrDefault(id);
            var optionRefs = narrative.ValueKind == JsonValueKind.Object
                ? narrative.GetProperty("decision_option_refs").EnumerateArray().Select(reference =>
                    (Text(reference, "analysis_block_id"), Text(reference, "option_id"))).ToHashSet()
                : null;
            var option = related.SelectMany(block => block.GetProperty("analysis_output")
                .GetProperty("decision_options").EnumerateArray().Select(candidate =>
                    (BlockId: Text(block, "analysis_block_id")!, OptionId: Text(candidate, "option_id")!, Card: candidate)))
                .FirstOrDefault(candidate => (optionRefs is null || optionRefs.Contains((candidate.BlockId, candidate.OptionId))) &&
                    IsCompleteProposal(candidate.Card));
            if (option.Card.ValueKind == JsonValueKind.Object)
            {
                selectedOptions.Add(new(id, option.BlockId, option.OptionId));
            }
            var title = narrative.ValueKind == JsonValueKind.Object
                ? RenderNumbers(Text(narrative, "title_fa")!)
                : Text(item, "display_label_fa")!;
            var number = Text(item, "value_ref") is { } numberId ? numbers[numberId] : null;
            if (eligible)
            {
                var line = narrative.ValueKind == JsonValueKind.Object
                    ? RenderNumbers(Text(narrative, "narrative_fa")!)
                    : number is not null
                        ? title + " با مقدار ثبت‌شدهٔ " + FormatNumber(number.Value) + " گزارش شده است."
                        : "نشانه در گزارش ثبت شده و مقدار قابل استناد در دسترس نیست.";
                briefLines.Add(line);
                if (acceptedCauses.Length > 0)
                {
                    briefLines.AddRange(acceptedCauses.Select(cause => "علت محتمل: " + cause.text_fa));
                }
                else
                {
                    briefLines.Add("تحلیل علّی قابل استناد در دسترس نیست.");
                }

                if (option.Card.ValueKind == JsonValueKind.Object)
                {
                    briefLines.Add("اقدام پیشنهادی برای بررسی مدیر: " + RenderNumbers(Text(option.Card, "action_fa")!));
                }
            }

            return new
            {
                item_id = id, title_fa = title, status = Text(item, "status"),
                kpi_id = Text(item, "kpi_id") ?? "",
                entity_id = Text(item, "entity_id"), dim = Text(item, "dimension") ?? "",
                kpi_date = item.GetProperty("observed_on"), value = number?.Value,
                causes = acceptedCauses, owner_manager_id = Text(item, "owner_manager_id") ?? "",
                decision_card = option.Card.ValueKind == JsonValueKind.Object ? option.Card : (JsonElement?)null
            };
        }).ToArray();

        var followupProse = prose?.GetProperty("followup_narratives").EnumerateArray().ToArray() ?? [];
        var followups = report.GetProperty("decision_followups").EnumerateArray().Select(item =>
        {
            var id = Text(item, "decision_id");
            var source = Text(item, "followup_ref");
            var detail = followupProse.FirstOrDefault(row => Text(row, "decision_id") == id &&
                (OptionalText(row, "followup_ref") is not { } reference || reference == source));
            var text = detail.ValueKind == JsonValueKind.Object
                ? RenderNumbers(Text(detail, "detail_fa")!)
                : Text(item, "detail_fa")!;
            briefLines.Add(text);
            var direction = Text(item, "assessment_status");
            var result = new Dictionary<string, string?>
            {
                ["decision_id"] = id, ["kpi_id"] = Text(item, "kpi_id"), ["entity_id"] = Text(item, "entity_id"),
                ["detail_fa"] = text
            };
            if (direction is "improved" or "worsened" or "no_change" or "too_early")
            {
                result["effect_direction"] = direction;
            }

            return result;
        }).ToArray();
        var issues = report.GetProperty("data_issues").EnumerateArray().Select(item =>
        {
            var sourceName = MapSource(Text(item, "source")!);
            var type = Text(item, "type");
            return new
            {
                source = sourceName,
                type = type is "missing" or "late_arrival" or "duplicate" or "schema_change" or "late_correction"
                    ? type : "other",
                data_day = item.GetProperty("data_day"),
                detail_fa = "محدودیت منبع در زمان آماده‌سازی گزارش ثبت شده است."
            };
        }).ToArray();
        if (issues.Length > 0)
        {
            briefLines.Add("محدودیت‌های داده در بخش کیفیت گزارش ثبت شده‌اند.");
        }

        var payload = JsonSerializer.Serialize(new
        {
            report_day = report.GetProperty("report_day"),
            manager_id = input.RootElement.GetProperty("manager_context").GetProperty("manager_id"),
            items,
            numbers = projection.Metrics.Select(number => new
            {
                kpi_id = number.KpiId, entity_id = number.ScopeId, dim = number.DimensionValue ?? "",
                kpi_date = number.Period, value = number.Value, query_id = number.QueryId
            }).ToArray(),
            open_items = report.GetProperty("open_items").EnumerateArray().Select(item =>
            {
                var open = new Dictionary<string, object?>
                {
                    ["kpi_id"] = Text(item, "kpi_id") ?? "",
                    ["entity_id"] = Text(item, "entity_id"),
                    ["dim"] = Text(item, "dimension") ?? ""
                };
                if (item.GetProperty("since_day").ValueKind == JsonValueKind.Number)
                {
                    open["since_day"] = item.GetProperty("since_day").GetInt32();
                }

                return open;
            }).ToArray(),
            data_issues = issues.Select(issue => issue.source is null
                ? (object)new { issue.type, issue.detail_fa }
                : issue.data_day.ValueKind == JsonValueKind.Null
                    ? new { issue.source, issue.type, issue.detail_fa }
                    : issue).ToArray(),
            decision_followups = followups,
            text_fa = string.Join("\n\n", briefLines)
        });
        return new(payload, selectedOptions);

        string RenderNumbers(string text) => ReportLocalRules.RenderNumbers(text, id =>
            numbers.TryGetValue(id, out var number) ? FormatNumber(number.Value) :
                throw new InvalidDataException("A narrative number is missing its reauthorized observation."));

        bool IsCompleteProposal(JsonElement option)
        {
            if (Text(option, "proposed_owner_entity_id") is null || Text(option, "deadline_proposal") is null ||
                option.GetProperty("success_metric_proposal") is not { ValueKind: JsonValueKind.Object } criterion)
            {
                return false;
            }

            var guardrails = criterion.GetProperty("guardrails");
            return HasValue(criterion, "target_value_ref", "proposed_target_value")
                && guardrails.GetArrayLength() > 0
                && guardrails.EnumerateArray().All(guardrail => HasValue(guardrail, "limit_ref", "proposed_limit_value"));
        }

        bool HasValue(JsonElement metric, string reference, string explicitValue) =>
            Text(metric, reference) is { } id ? numbers.ContainsKey(id) :
                metric.TryGetProperty(explicitValue, out var value) && value.TryGetDecimal(out _);
    }

    private static string? MapSource(string source) => source switch
    {
        "crm" or "crm_lead_events" => "crm",
        "orders" or "order_events" => "orders",
        "tickets" or "ticket_events" => "tickets",
        "tasks" or "task_events" => "tasks",
        "marketing" or "marketing_spend" => "marketing",
        "sessions" or "web_sessions" => "sessions",
        "availability" or "staff_availability" => "availability",
        _ => null
    };

    private static string FormatNumber(decimal number) =>
        string.Concat(number.ToString(CultureInfo.InvariantCulture).Select(character => character switch
        {
            >= '0' and <= '9' => (char)('۰' + character - '0'),
            '.' => '٫',
            _ => character
        }));

    private static string? Text(JsonElement root, string name) => root.GetProperty(name).GetString();

    private static string? OptionalText(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.GetString() : null;
}
