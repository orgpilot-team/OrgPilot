using System.Text.Json;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record AcceptedWriterInsight(string BlockId, string EpisodeId, JsonElement Output,
    JsonElement? MetricProofs = null);

internal sealed record PreparedWriterInput(string InputJson, ScopedReportEvidence Evidence,
    IReadOnlyList<AuthorizedReportMetric> Metrics);

internal static class ReportWriterProjection
{
    internal static bool Matches(LeasedAgentContext job, ReportEvidenceRead read)
    {
        if (job.JobType != "WriteManagerReport" || job.Context.ContractVersion != "1.0" ||
            job.Context.PromptVersion != "report-v1" || job.Context.Resource != "report-package" ||
            job.Context.Purpose != "monitor-performance" ||
            read is not { Evidence: { } evidence, Canonical: { } canonical } ||
            read.Outcome is not ("available" or "data_unavailable") ||
            job.Context.SnapshotId != evidence.Snapshot.Id ||
            job.Context.OrganizationVersion != evidence.Snapshot.OrganizationVersion ||
            job.Context.PolicyVersion != evidence.Snapshot.PolicyVersion ||
            job.Context.EvidenceRefs.Count != 1 || job.Context.EvidenceRefs[0] != evidence.ReportId ||
            job.Context.SubjectRef != evidence.ReportId ||
            job.Context.ScopeFingerprint != ReportAnalysisProjection.ScopeFingerprint(evidence.Snapshot,
                job.Context.ScopeId, canonical.VisibleScopeIds))
        {
            return false;
        }

        var source = canonical.Report;
        var scope = source.Candidate.GetProperty("Scope");
        return scope.GetProperty("ManagerId").GetString() == job.Context.ActorId &&
            scope.GetProperty("EntityId").GetString() == job.Context.ScopeId &&
            scope.GetProperty("OrganizationVersion").GetString() == job.Context.OrganizationVersion &&
            source.Evidence.GetProperty("Versions").GetProperty("Configuration").GetString() ==
                job.Context.ConfigurationVersion;
    }

    internal static PreparedWriterInput? Build(LeasedAgentContext job, ReportEvidenceRead read,
        IReadOnlyList<AcceptedWriterInsight> insights, IReadOnlyList<AuthorizedReportMetric>? additionalNumbers = null)
    {
        if (!Matches(job, read))
        {
            return null;
        }

        var canonical = read.Canonical!;
        var source = canonical.Report;
        var recipient = source.Evidence.TryGetProperty("RecipientContext", out var storedRecipient)
            && storedRecipient.ValueKind == JsonValueKind.Object ? storedRecipient : (JsonElement?)null;
        var signalContext = recipient?.GetProperty("Signals").EnumerateArray()
            .ToDictionary(item => Text(item, "EpisodeId")!, StringComparer.Ordinal) ?? [];
        var canonicalMetrics = ReportMetricProjection.Build(read);
        if (canonicalMetrics.Count != read.Evidence!.Numbers.Distinct().Count())
        {
            return null;
        }
        var metrics = canonicalMetrics.Concat(additionalNumbers ?? []).OrderBy(metric => metric.Id, StringComparer.Ordinal)
            .ToArray();

        // Metric grants and recipient-bound escalation summaries are distinct. Only the
        // former may contribute measurements, team details or analysis anchors.
        var occurrences = source.Evidence.GetProperty("Signals").EnumerateArray()
            .ToDictionary(item => Text(item, "EpisodeId")!, item => item.GetProperty("Condition"), StringComparer.Ordinal);
        var visibleOccurrences = occurrences.Where(item =>
                canonical.VisibleScopeIds.Contains(Text(item.Value, "ScopeId") ?? ""))
            .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal);
        var isSenior = recipient is { } seniorContext && Text(seniorContext, "ManagementLevel") == "organization";

        var items = ProjectItems("Items");
        var openItems = ProjectItems("OpenItems");
        var approvedNumberIds = metrics.Select(metric => metric.Id).ToHashSet(StringComparer.Ordinal);
        var blocks = insights.Where(insight => visibleOccurrences.ContainsKey(insight.EpisodeId) &&
                InspectsApprovedNumbers(insight.Output, approvedNumberIds))
            .Select(insight => new
            {
                analysis_block_id = insight.BlockId,
                analysis_output = insight.Output,
                related_item_ids = items.Where(item => item.episode_refs.Contains(insight.EpisodeId, StringComparer.Ordinal))
                    .Select(item => item.item_id).ToArray()
            })
            .Where(block => block.related_item_ids.Length > 0).ToArray();

        var followups = source.Evidence.GetProperty("FollowUps").EnumerateArray()
            .Where(item => canonical.VisibleScopeIds.Contains(Text(item, "ScopeId") ?? "") &&
                canonical.VisibleScopeIds.Contains(FollowUpScope(item) ?? ""))
            .Select(item => new
            {
                decision_id = Text(item, "DecisionId"),
                followup_ref = Text(item, "Id"),
                kpi_id = Text(item, "KpiId"),
                entity_id = FollowUpScope(item),
                assessment_status = Text(item, "AssessmentStatus"),
                detail_fa = (item.TryGetProperty("ExecutionRef", out var execution) &&
                    execution.GetString()?.StartsWith("synthetic-fixture/", StringComparison.Ordinal) == true
                        ? "ارزیابی آزمایشی بر مبنای اجرای فرضی تصمیم: " : "") +
                    FollowUpText(Text(item, "AssessmentStatus")),
                number_refs = Array.Empty<string>()
            }).ToArray();
        var json = JsonSerializer.Serialize(new
        {
            schema_version = "1.0",
            manager_context = new
            {
                manager_id = job.Context.ActorId,
                management_level = recipient is { } recipientContext ? Text(recipientContext, "ManagementLevel") : "manager",
                scope_name_fa = recipient is { } scopeContext && Text(scopeContext, "ManagementLevel") == "organization"
                    ? "سازمان" : job.Context.ScopeId,
                report_length = "standard",
                preferred_kpi_ids = Array.Empty<string>(),
                priority_kpi_ids = recipient?.GetProperty("PriorityKpiIds").Deserialize<string[]>() ?? []
            },
            report_context = new
            {
                report_day = source.ReportDay,
                data_through = source.Cutoff,
                items,
                open_items = openItems.Select(item => new
                {
                    item.item_id, item.kpi_id, item.entity_id, item.dimension, item.status,
                    since_day = item.episode_refs.Select(id => signalContext.GetValueOrDefault(id))
                        .Where(row => row.ValueKind == JsonValueKind.Object)
                        .Select(row => (int?)row.GetProperty("OpenedDay").GetInt32()).Min()
                }).ToArray(),
                health_summary = metrics.Length > 0 && items.All(item => !item.narrative_eligible)
                    ? new { detail_fa = "در داده‌های این گزارش، نشانه‌ای برای اعلام تازه گزینش نشده است.",
                        number_refs = Array.Empty<string>() } : null,
                decision_followups = followups,
                data_issues = source.Candidate.GetProperty("DataIssues").EnumerateArray().Select(issue => new
                {
                    source = Text(issue, "Source"),
                    type = Text(issue, "Type"),
                    data_day = issue.GetProperty("DropDay").GetInt32() is > 0 and var day ? day : (int?)null,
                    detail_fa = (string?)null
                }).ToArray()
            },
            validated_insights = blocks,
            approved_numbers = metrics.Select(metric => new
            {
                id = metric.Id, value = metric.Value, unit = metric.Unit, label_fa = metric.Label
            }).ToArray()
        });
        var approved = read.Evidence with
        {
            Numbers = metrics.Select(metric => new ReportEvidenceNumber(metric.ScopeId, metric.KpiId, metric.Period,
                metric.Value, metric.QueryId, metric.DimensionType, metric.DimensionValue)).ToArray()
        };
        return ReportMessageSchema.IsValid("WriterInput", json) ? new(json, approved, metrics) : null;

        string? EscalationFor(string episode)
        {
            var context = signalContext.GetValueOrDefault(episode);
            if (context.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var reference = Text(context, "EscalationRef");
            return reference == source.ResultId + "/" + episode + "/" + job.Context.ActorId + "/escalation"
                ? reference : null;
        }

        bool CanSummarize(string episode) => isSenior && occurrences.ContainsKey(episode) &&
            EscalationFor(episode) is not null;

        WriterItem[] ProjectItems(string property) => source.Candidate.GetProperty(property).EnumerateArray()
            .Select(ProjectItem).OfType<WriterItem>().ToArray();

        WriterItem? ProjectItem(JsonElement item)
        {
            var episodeIds = item.GetProperty("EpisodeIds").EnumerateArray().Select(id => id.GetString()!)
                .Where(episode => visibleOccurrences.ContainsKey(episode) || CanSummarize(episode))
                .Distinct(StringComparer.Ordinal).ToArray();
            if (episodeIds.Length == 0)
            {
                return null;
            }

            var status = Text(item, "Status")!;
            var evidenceContext = episodeIds.Select(id => signalContext.GetValueOrDefault(id))
                .Where(value => value.ValueKind == JsonValueKind.Object).ToArray();
            var escalationRefs = episodeIds.Select(EscalationFor).OfType<string>().ToArray();
            var narrativeEligible = status is "new" or "escalated" ||
                evidenceContext.Any(row => row.GetProperty("NarrativeEligible").GetBoolean());
            var occurrenceRefs = episodeIds.Select(id => source.ResultId + "/" + id).ToArray();
            var historyRefs = evidenceContext.Select(row => Text(row, "EpisodeId")!).ToArray();

            // A routed-only item stays visible as an organization-level summary. It
            // intentionally carries no restricted KPI, value, dimension, query or owner.
            var anchor = episodeIds.FirstOrDefault(visibleOccurrences.ContainsKey);
            if (anchor is null)
            {
                return new(Text(item, "Id")!, episodeIds, occurrenceRefs, status, null,
                    job.Context.ScopeId, null, source.Cutoff, null, "هشدار ارجاع‌شده به مدیر ارشد",
                    null, null, [], escalationRefs, historyRefs, narrativeEligible);
            }

            var condition = visibleOccurrences[anchor];
            var kpi = Text(condition, "KpiId");
            var scope = Text(condition, "ScopeId")!;
            var dimension = Text(condition, "Dimension");
            var lineage = condition.GetProperty("Evidence");
            var query = Text(lineage, "QueryId");
            var value = condition.GetProperty("Value").GetDecimal();
            var number = canonicalMetrics.SingleOrDefault(metric => metric.ScopeId == scope && metric.KpiId == kpi &&
                metric.DimensionValue == dimension && metric.QueryId == query && metric.Value == value);
            var comparisons = metrics.Where(metric => metric.ScopeId == scope && metric.KpiId == kpi &&
                metric.DimensionValue == dimension && metric.Period < source.Cutoff)
                .Select(metric => metric.Id).ToArray();
            var observedOn = Text(lineage, "ObservedOn") is { } measured
                ? DateOnly.ParseExact(measured, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
                : source.Cutoff;
            return new(Text(item, "Id")!, episodeIds, occurrenceRefs, status, kpi, scope, dimension,
                observedOn, Text(condition, "OwnerId"), number?.Label ?? "نشانهٔ مدیریتی", number?.Id,
                null, comparisons, escalationRefs, historyRefs, narrativeEligible);
        }
    }

    private static string FollowUpText(string? status) => status switch
    {
        "improved" => "طبق ارزیابی ثبت‌شده، شاخص بهبود یافته است.",
        "worsened" => "طبق ارزیابی ثبت‌شده، شاخص افت کرده است.",
        "no_change" => "طبق ارزیابی ثبت‌شده، تغییر معناداری مشاهده نشده است.",
        "too_early" => "پنجرهٔ ارزیابی اثر هنوز کامل نشده است.",
        "insufficient_data" => "برای ارزیابی اثر، دادهٔ مقایسه‌ای کافی در دسترس نیست.",
        _ => "اثر قابل جدا کردن نیست."
    };

    private static string? Text(JsonElement value, string key) => value.GetProperty(key).GetString();

    private static string? FollowUpScope(JsonElement item) =>
        item.TryGetProperty("TargetScopeId", out var scope) && scope.GetString() is { } target
            ? target : Text(item, "ScopeId");

    // Keep the whole accepted block or omit it. The Writer cannot reproduce
    // numbers from an Analyzer-only history query without the applicable proof.
    private static bool InspectsApprovedNumbers(JsonElement value, IReadOnlySet<string> numbers) =>
        value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject().All(item => InspectsApprovedNumbers(item.Value, numbers)),
            JsonValueKind.Array => value.EnumerateArray().All(item => InspectsApprovedNumbers(item, numbers)),
            JsonValueKind.String => ReportLocalRules.ReferencedNumbers(value.GetString()!).All(numbers.Contains),
            _ => true
        };

    private sealed record WriterItem(string item_id, string[] episode_refs, string[] occurrence_refs, string status,
        string? kpi_id, string entity_id, string? dimension, DateOnly observed_on, string? owner_manager_id,
        string display_label_fa, string? value_ref, string? target_ref, string[] comparison_refs,
        string[] escalation_refs, string[] history_refs, bool narrative_eligible);
}
