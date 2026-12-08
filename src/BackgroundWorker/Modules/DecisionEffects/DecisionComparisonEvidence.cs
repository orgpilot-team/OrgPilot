using System.Text.Json;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;
using OrgPilot.BackgroundWorker.Modules.Snapshots;
using OrgPilot.BackgroundWorker.Modules.Workflows;

namespace OrgPilot.BackgroundWorker.Modules.DecisionEffects;

// Use only a comparator included in the exact human-confirmed criterion.
// A coincident event is evidence of confounding, never proof of causation.
internal static class DecisionComparisonEvidence
{
    internal static EffectComparisonContext Select(ExecutedDecisionEvidence decision, DateOnly start,
        ProjectionData projection, IReadOnlyDictionary<string,KpiDefinition> definitions,
        IReadOnlyDictionary<string,KpiRun> runs, ReportOrganization organization,
        IReadOnlyList<ExecutedDecisionEvidence> executed, TimeZoneInfo zone)
    {
        var days = decision.Criterion.MeasurementDays;
        if (days is < 3 or > 5) return new(false, [], null, null);
        var from = start.AddDays(-days);
        var through = start.AddDays(days - 1);
        var snapshot = projection.Snapshot;
        if (snapshot.Cutoff < through) return new(false, [], null, null);

        var confounders = new HashSet<string>(StringComparer.Ordinal);
        bool Overlaps(string a, string b) => organization.Covers(a,b) || organization.Covers(b,a);
        bool InWindow(ExecutedDecisionEvidence d)
        {
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(d.ExecutedAt, zone).DateTime);
            return date <= through && date.AddDays(d.Criterion.MeasurementDays - 1) >= from;
        }

        foreach (var other in executed.Where(other => other.DecisionId != decision.DecisionId &&
            InWindow(other) && Overlaps(other.ScopeId, decision.ScopeId)))
            confounders.Add("decision/" + other.ExecutionRef);

        var facts = snapshot.Facts.Where(fact => fact.EffectiveDate >= from && fact.EffectiveDate <= through).ToArray();
        foreach (var fact in facts.Where(fact => fact.Source == "orders"))
        {
            using var json = JsonDocument.Parse(fact.ValuesJson);
            if (json.RootElement.TryGetProperty("campaign_id", out var campaign) &&
                campaign.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(campaign.GetString()))
                confounders.Add("campaign/" + IntakeFingerprint.Of(campaign.GetString()));
        }

        var staffing = new Dictionary<DateOnly, List<string>>();
        foreach (var fact in facts.Where(fact => fact.Source == "staff_availability"))
        {
            using var json = JsonDocument.Parse(fact.ValuesJson);
            if (!json.RootElement.TryGetProperty("team_id", out var team) || team.GetString() is not { } scope ||
                !organization.Covers(decision.ScopeId, scope)) continue;
            if (!staffing.TryGetValue(fact.EffectiveDate, out var day))
                staffing[fact.EffectiveDate] = day = [];
            day.Add(fact.ValuesJson);
        }

        if (staffing.Values.Select(day => IntakeFingerprint.Of(day.Order(StringComparer.Ordinal).Select(value =>
            {
                using var json = JsonDocument.Parse(value);
                return new { Staff = json.RootElement.GetProperty("staff_id").GetString(),
                    Status = json.RootElement.GetProperty("status").GetString(),
                    Team = json.RootElement.GetProperty("team_id").GetString() };
            }).OrderBy(x => x.Staff, StringComparer.Ordinal).ThenBy(x => x.Team, StringComparer.Ordinal).ToArray()))
            .Distinct().Skip(1).Any())
            confounders.Add("staffing/" + snapshot.Id);

        var refs = confounders.Order(StringComparer.Ordinal).ToArray();
        var contextSources = new[] { "orders", "staff_availability" }.ToHashSet(StringComparer.Ordinal);
        if (snapshot.Issues.Any(issue => contextSources.Contains(issue.Source) &&
                issue.Type is "missing" or "invalid" &&
                (issue.EffectiveDate is null || issue.EffectiveDate <= through && issue.EffectiveDate >= from)))
            return new(false, refs, null, null);

        // A complete observed window without a recorded confounder permits a limited
        // before/after estimate. An absent comparator must not suppress every ordinary
        // decision, but a confounded window still needs the approved adjustment.
        if (decision.Criterion.ComparisonPlan is null)
        {
            // Empty or partial source coverage cannot establish an unconfounded window.
            var completeStaffing = Enumerable.Range(0, through.DayNumber - from.DayNumber + 1)
                .All(offset => staffing.ContainsKey(from.AddDays(offset)));
            return new(completeStaffing && facts.Any(fact => fact.Source == "orders"), refs, null, null);
        }

        if (decision.Criterion.ComparisonPlan is not { } plan || plan.DefinitionId is not { } version ||
            plan.Method is not ("workload" or "comparable") ||
            !organization.Covers(decision.ScopeId, plan.EntityId) ||
            !definitions.TryGetValue(plan.KpiId, out var definition) || definition.Id != version ||
            definition.EntityId != plan.EntityId || !runs.TryGetValue(version, out var series) ||
            series.SnapshotId != snapshot.Id || series.ProjectionHash != projection.Hash)
            return new(false, refs, null, null);

        // A missing or invalid dependency cannot establish an unconfounded comparison.
        var required = definition.Dependencies.Concat(new[] { "orders", "staff_availability" }).ToHashSet();
        if (snapshot.Issues.Any(issue => required.Contains(issue.Source) && issue.Type is "missing" or "invalid" &&
                (issue.EffectiveDate is null || issue.EffectiveDate <= through && issue.EffectiveDate >= from)))
            return new(false, refs, null, null);

        var target = decision.Criterion.Target;
        if (plan.Method == "workload" && plan.EntityId == target.EntityId)
        {
            // The chosen adjustment is explicit in the confirmed decision; keep the reason
            // even if no coincident campaign or staffing change was recorded.
            refs = [.. refs, "confirmed-workload-adjustment/" + decision.ExecutionRef];
            return new(true, refs, new(series,null), null);
        }

        if (plan.Method == "comparable" && !Overlaps(plan.EntityId,target.EntityId) &&
            !executed.Any(other => other.DecisionId != decision.DecisionId && InWindow(other) &&
                Overlaps(other.ScopeId, plan.EntityId)))
        {
            refs = [.. refs, "confirmed-comparable-adjustment/" + decision.ExecutionRef];
            return new(true, refs, null, new(series,null));
        }
        return new(false, refs, null, null);
    }
}
