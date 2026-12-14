using System.Text.Json;
using System.Text.Json.Nodes;
using OrgPilot.BackendApi.Modules.AnalysisCoordination;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.Configuration;

namespace OrgPilot.BackendApi.Modules.PublicationDelivery;

internal sealed record AnalysisAnchor(string EpisodeId, string Kind, string OwnerId, int Severity,
    int Direction, decimal Deviation, AuthorizedReportMetric Metric);

internal sealed record PreparedAnalysisInput(string InputJson, string ProvenanceJson);

internal static class ReportAnalysisProjection
{
    internal static string ScopeFingerprint(EvidenceSnapshot snapshot, string scopeId,
        IEnumerable<string> visibleScopeIds) =>
        ConfigurationFingerprint.Of(new
        {
            snapshot.OrganizationVersion,
            snapshot.PolicyVersion,
            ScopeId = scopeId,
            VisibleScopes = visibleScopeIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            Resource = "metrics",
            Purpose = "monitor-performance"
        });

    // Start with the selected canonical occurrence, not a model-selected KPI or a raw
    // report payload. Only the same-day KPI path is supported here; historical and
    // workflow evidence require their own proven anchor before dispatch.
    internal static AnalysisAnchor? Select(LeasedAgentContext job, ReportEvidenceRead read)
    {
        if (job.JobType != "AnalyzeSignal" || job.Context.SubjectRef is not { } episodeId ||
            job.Context.Resource != "report-package" || job.Context.Purpose != "monitor-performance" ||
            job.Context.ContractVersion != "1.0" || job.Context.PromptVersion != "report-v1" ||
            read is not { Outcome: "available", Evidence: { } evidence, Canonical: { } canonical } ||
            job.Context.SnapshotId != evidence.Snapshot.Id ||
            job.Context.OrganizationVersion != evidence.Snapshot.OrganizationVersion ||
            job.Context.PolicyVersion != evidence.Snapshot.PolicyVersion ||
            !job.Context.EvidenceRefs.Contains(evidence.ReportId, StringComparer.Ordinal) ||
            job.Context.ScopeFingerprint != ScopeFingerprint(evidence.Snapshot, job.Context.ScopeId,
                canonical.VisibleScopeIds))
        {
            return null;
        }

        var source = canonical.Report;
        var scope = source.Candidate.GetProperty("Scope");
        var signals = source.Evidence.GetProperty("Signals").EnumerateArray().ToArray();
        var visibleEpisodes = signals.Where(item => item.GetProperty("Condition").GetProperty("ScopeId")
                .GetString() is { } signalScope && canonical.VisibleScopeIds.Contains(signalScope))
            .Select(item => item.GetProperty("EpisodeId").GetString()).ToHashSet(StringComparer.Ordinal);
        if (scope.GetProperty("ManagerId").GetString() != job.Context.ActorId ||
            scope.GetProperty("EntityId").GetString() != job.Context.ScopeId ||
            scope.GetProperty("OrganizationVersion").GetString() != job.Context.OrganizationVersion ||
            source.Evidence.GetProperty("Versions").GetProperty("Configuration").GetString() !=
                job.Context.ConfigurationVersion ||
            !source.Candidate.GetProperty("Items").EnumerateArray().Any(item =>
                visibleEpisodes.Contains(episodeId) &&
                item.GetProperty("EpisodeIds").EnumerateArray().Any(id => id.GetString() == episodeId)))
        {
            return null;
        }

        var occurrences = signals
            .Where(item => item.GetProperty("EpisodeId").GetString() == episodeId).ToArray();
        if (occurrences.Length != 1)
        {
            return null;
        }

        var condition = occurrences[0].GetProperty("Condition");
        var lineage = condition.GetProperty("Evidence");
        var scopeId = condition.GetProperty("ScopeId").GetString();
        var kpiId = condition.GetProperty("KpiId").GetString();
        var queryId = lineage.GetProperty("QueryId").GetString();
        var observedOn = lineage.GetProperty("ObservedOn");
        var severity = condition.GetProperty("Severity").GetInt32();
        var direction = condition.GetProperty("Direction").GetInt32();
        if (scopeId is null || !canonical.VisibleScopeIds.Contains(scopeId) ||
            kpiId is null || queryId is null || observedOn.ValueKind != JsonValueKind.String ||
            observedOn.Deserialize<DateOnly>() != source.Cutoff || severity is not (1 or 2) ||
            direction is not (1 or -1))
        {
            return null;
        }

        var dimension = condition.GetProperty("Dimension").GetString();
        var matches = ReportMetricProjection.Build(read).Where(metric => metric.ScopeId == scopeId &&
            metric.KpiId == kpiId && metric.QueryId == queryId && metric.DimensionValue == dimension &&
            metric.Period == source.Cutoff && metric.Value == condition.GetProperty("Value").GetDecimal()).ToArray();
        if (matches.Length != 1)
        {
            return null;
        }

        var kind = condition.GetProperty("Kind").GetString();
        var owner = condition.GetProperty("OwnerId").GetString();
        return string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(owner) ? null :
            new(episodeId, kind, owner, severity, direction, condition.GetProperty("Deviation").GetDecimal(),
                matches[0]);
    }

    internal static PreparedAnalysisInput? Build(LeasedAgentContext job, ReportEvidenceRead read,
        ScopedReportDefinition definition)
    {
        if (Select(job, read) is not { } anchor ||
            definition.DefinitionId != anchor.Metric.DefinitionId || definition.KpiId != anchor.Metric.KpiId ||
            definition.ScopeId != anchor.Metric.ScopeId || definition.Direction != anchor.Direction ||
            definition.Name != anchor.Metric.Label || definition.Unit != anchor.Metric.Unit ||
            definition.Precision != anchor.Metric.Precision)
        {
            return null;
        }

        var source = read.Canonical!.Report;
        var metric = anchor.Metric;
        var records = new List<object>();
        var witnesses = new Dictionary<string, string[]>(StringComparer.Ordinal);
        // All observations and derived comparisons from one query/definition share the
        // source identities. Different dimensions or thresholds cannot fabricate
        // independent witnesses for a probable cause.
        var identities = definition.Dependencies.Select(dependency => "source:" + dependency)
            .Append("query:" + metric.QueryId).Append("definition:" + definition.DefinitionId)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        void AddMetric(string id, string measure, decimal value, string unit, string? dimensionType,
            string? dimensionValue, string? queryId, int? precision, string[] sourceRefs)
        {
            records.Add(new
            {
                id, kind = "metric", entity_id = metric.ScopeId, period_start = metric.Period,
                period_end = metric.Period,
                payload = new
                {
                    kpi_id = metric.KpiId, dimension_type = dimensionType, dimension_value = dimensionValue,
                    measure, value, unit, query_id = queryId, definition_id = definition.DefinitionId, precision
                },
                source_refs = sourceRefs
            });
            witnesses.Add(id, identities);
        }

        var points = ReportMetricProjection.Build(read).Where(point => point.ScopeId == metric.ScopeId &&
            point.QueryId == metric.QueryId && point.DefinitionId == metric.DefinitionId &&
            point.KpiId == metric.KpiId && point.Period == metric.Period &&
            point.Unit == metric.Unit && point.Precision == metric.Precision).ToArray();
        foreach (var point in points)
        {
            AddMetric(point.Id, point.KpiId, point.Value, point.Unit, point.DimensionType,
                point.DimensionValue, point.QueryId, point.Precision, [point.QueryId]);
        }

        string? Threshold(string measure, decimal? value)
        {
            if (value is null)
            {
                return null;
            }

            var id = "metric-" + ConfigurationFingerprint.Of(new { definition.DefinitionId, measure });
            AddMetric(id, measure, value.Value, definition.Unit, null, null, null,
                definition.Precision, [definition.DefinitionId]);
            return id;
        }

        var targetRef = Threshold("target", definition.Target);
        var warnRef = Threshold("warning_threshold", definition.Warn);
        var critRef = Threshold("critical_threshold", definition.Crit);
        var issues = new List<string>();
        var dependencySet = definition.Dependencies.ToHashSet(StringComparer.Ordinal);
        foreach (var issue in source.Candidate.GetProperty("DataIssues").EnumerateArray())
        {
            var name = issue.GetProperty("Source").GetString()!;
            if (!dependencySet.Contains(name))
            {
                continue;
            }

            var date = issue.GetProperty("EffectiveDate");
            var period = date.ValueKind == JsonValueKind.Null ? source.Cutoff : date.Deserialize<DateOnly>();
            if (period > source.Cutoff)
            {
                continue;
            }

            var id = "issue-" + ConfigurationFingerprint.Of(new { source.ResultId, Issue = issue });
            if (witnesses.ContainsKey(id))
            {
                continue;
            }

            var dropDay = issue.GetProperty("DropDay").GetInt32();
            records.Add(new
            {
                id, kind = "data_issue", entity_id = metric.ScopeId, period_start = period, period_end = period,
                payload = new
                {
                    source = name, type = issue.GetProperty("Type").GetString(),
                    data_day = dropDay > 0 ? (int?)dropDay : null, detail_fa = issue.GetProperty("Code").GetString()
                },
                source_refs = new[] { read.Evidence!.EvidenceId }
            });
            witnesses.Add(id, ["source:" + name]);
            issues.Add(id);
        }

        var decisionReferences = new List<string>();
        if (source.Evidence.TryGetProperty("DecisionHistory", out var history))
        {
            foreach (var decision in history.EnumerateArray()
                .Where(record => record.GetProperty("ScopeId").GetString() == metric.ScopeId)
                .Reverse().Take(8))
            {
                var day = decision.GetProperty("DecidedOn").Deserialize<DateOnly>();
                if (day > source.Cutoff)
                {
                    continue;
                }

                var decisionId = decision.GetProperty("Id").GetString()!;
                var sourceRef = decision.GetProperty("SourceRef").GetString()!;
                var id = "decision-" + ConfigurationFingerprint.Of(new { decisionId, sourceRef });
                records.Add(new
                {
                    id, kind = "decision", entity_id = metric.ScopeId, period_start = day, period_end = day,
                    payload = new
                    {
                        decision_id = decisionId, action_fa = decision.GetProperty("Action").GetString(),
                        owner_id = decision.GetProperty("ManagerId").GetString(), decision_date = day
                    },
                    source_refs = new[] { sourceRef }
                });
                witnesses.Add(id, [sourceRef + "/" + decisionId]);
                decisionReferences.Add(id);
            }
        }

        var message = JsonSerializer.SerializeToNode(new
        {
            schema_version = "1.0",
            signal = new
            {
                signal_id = anchor.EpisodeId, kpi_id = metric.KpiId, entity_id = metric.ScopeId,
                dimension = metric.DimensionValue, owner_manager_id = anchor.OwnerId, observed_on = metric.Period,
                severity = anchor.Severity == 1 ? "warning" : "critical", detection_reason = anchor.Kind,
                value_ref = metric.Id, baseline_ref = (string?)null, deviation_ref = (string?)null
            },
            kpi_definition = new
            {
                name_fa = definition.Name, unit = definition.Unit, direction = definition.Direction,
                rule = definition.Rule, target_ref = targetRef, warn_ref = warnRef, crit_ref = critRef
            },
            evidence = records,
            breakdowns = points.Where(point => point.DimensionValue is not null && point.Id != metric.Id)
                .Select(point => point.Id).ToArray(),
            data_issues = issues
        })!.AsObject();
        if (decisionReferences.Count > 0)
        {
            message["decision_history"] = JsonSerializer.SerializeToNode(decisionReferences);
        }

        var input = message.ToJsonString();
        if (!ReportMessageSchema.IsValid("AnalysisInput", input))
        {
            return null;
        }

        // No actual report or raw query is copied into the model message. The separate
        // provenance records the immutable source links and authorized identity set.
        var provenance = JsonSerializer.Serialize(new
        {
            report_id = read.Evidence!.ReportId, evidence_id = read.Evidence.EvidenceId,
            result_id = source.ResultId, episode_id = anchor.EpisodeId, snapshot_id = read.Evidence.Snapshot.Id,
            scope_fingerprint = job.Context.ScopeFingerprint,
            organization_version = job.Context.OrganizationVersion, policy_version = job.Context.PolicyVersion,
            configuration_version = job.Context.ConfigurationVersion, witness_identities = witnesses
        });
        return new(input, provenance);
    }
}
