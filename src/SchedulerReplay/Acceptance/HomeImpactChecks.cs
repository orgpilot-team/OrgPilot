using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using OrgPilot.BackendApi.Modules.IdentityAccess;
using OrgPilot.BackendApi.Modules.ManagerInteraction;
using OrgPilot.BackgroundWorker.Modules.DecisionEffects;

namespace OrgPilot.Acceptance;

internal static class HomeImpactChecks
{
    internal static async Task RunAsync(NpgsqlDataSource api, NpgsqlDataSource fixture, PostgreSqlScopedQuery gateway,
        DecisionActor approver, DecisionActor assignee, EvidenceProjection projection, Action<bool, string> check)
    {
        var application = new ConfigurationBuilder().Build();
        var decisions = new PostgreSqlDecisionFollowUpStore(api);
        var service = new DecisionImpactService(decisions, new AccessPolicy(), gateway, application);
        var id = Guid.NewGuid();
        var cutoff = new DateOnly(2026, 11, 30);
        var startsOn = cutoff.AddDays(-2);
        var actual = new DateTimeOffset(2026, 11, 28, 8, 0, 0, TimeSpan.Zero);
        var execution = Guid.NewGuid();
        var criterion = new DecisionSuccessCriterion(
            new("KPI", "ORG", 15m, DecisionMetricComparison.GreaterThan, "fixture-def"), 3,
            new("KPI", "ORG", 20m, DecisionMetricComparison.LessThan, "fixture-def"));
        var card = new ReviewableDecisionCard(id.ToString(), 1, "ORG", "effect-version", "manual-validation/effect-version",
            approver.Id, "Verified decision", cutoff, criterion);
        var task = new DecisionTaskPlan(Guid.NewGuid(), "Execute decision", "T1", assignee.Id, actual.AddHours(1), null, true);
        var state = new DecisionFollowUp(new(card, DecisionReviewStatus.Confirmed), approver.Id, approver.OrganizationVersion,
            ["ORG"], [new(task, [])]);
        var actor = approver with { Today = cutoff.AddDays(1) };
        await decisions.UpdateAsync(id, Guid.NewGuid(), actor.Id, _ => state, default);
        check(await service.ReadAsync(actor, id, projection, null, default) is
            { MeasurementState: "awaiting_execution", Selected: null },
            "Home impact reports awaiting execution only for the authorized confirmed plan.");
        await decisions.UpdateAsync(id, execution, assignee.Id, _ => state with
        {
            Tasks = [new(task, [new(new(execution, FollowUpTaskStatus.Executed, actual, "verified-reference"), assignee.Id, actual)])]
        }, default);
        var stored = await decisions.ReadDecisionAsync(id, default) ?? throw new InvalidOperationException();
        var pendingActor = actor with { Today = cutoff };
        var pendingCards = await service.ReadSummariesAsync(pendingActor, projection, [stored], default);
        check(await service.ReadAsync(pendingActor, id, projection, null, default) is
            { MeasurementState: "awaiting_measurement", Latest: null, Selected: null } &&
            pendingCards[id] is { MeasurementState: "awaiting_measurement", Latest: null, TargetKpiId: "KPI",
                TargetValue: "15", Unit: null, Baseline: null, Observed: null, TargetMet: null },
            "An unfinished window has an awaiting state and recorded criterion even without an assessment.");
        var missingCards = await service.ReadSummariesAsync(actor, projection, [stored], default);
        check(await service.ReadAsync(actor, id, projection, null, default) is
            { Availability: "unavailable", MeasurementState: "assessment_unavailable", MeasurementAnchor: not null, Latest: null } &&
            missingCards[id] is { Availability: "unavailable", MeasurementState: "assessment_unavailable", Latest: null },
            "A finished measurement window with a missing record has an unavailable assessment.");

        var latest = new EffectAssessment(id.ToString(), projection.Snapshot.Id, cutoff, startsOn,
            cutoff, DecisionEffectStatus.Evaluated, EffectDirection.Improved, true, "query-org", 10m, 17m, 3m, "count",
            EffectEstimationMethod.ComparableCase, ["confirmed-assumption"], ["decision/private-execution"], "limited",
            null, null, new("KPI", "fixture-def", "query-org", cutoff, 17m, 20m, false));
        var earlier = projection.Snapshot.Id + "-earlier";
        var alternate = projection.Snapshot.Id + "-unrelated";
        await using (var seed = fixture.CreateCommand("""
            INSERT INTO snapshots.snapshots ("Id","ReportDay","Payload","TraceId")
            SELECT pins.id,"ReportDay","Payload","TraceId"
            FROM snapshots.snapshots CROSS JOIN unnest(ARRAY[@earlier,@alternate]) pins(id)
            WHERE "Id"=@current;
            INSERT INTO scoped_evidence.projections(snapshot_id,organization_version,policy_version,cutoff,
                organization,content_hash)
            SELECT pins.id,organization_version,policy_version,pins.cutoff,organization,content_hash
            FROM scoped_evidence.projections CROSS JOIN
                (VALUES (@earlier,DATE '2026-11-29'),(@alternate,DATE '2026-11-30')) pins(id,cutoff)
            WHERE snapshot_id=@current;
            INSERT INTO kpi.query_runs
                ("Id","SnapshotId","DefinitionId","TraceId","KpiId","Unit","Precision","ProjectionHash","Sql","ResultHash")
            SELECT 'query-home-unverified',@earlier,"DefinitionId","TraceId","KpiId","Unit","Precision","ProjectionHash","Sql","ResultHash"
            FROM kpi.query_runs WHERE "Id"='query-org';
            """))
        {
            seed.Parameters.AddWithValue("earlier", earlier);
            seed.Parameters.AddWithValue("alternate", alternate);
            seed.Parameters.AddWithValue("current", projection.Snapshot.Id);
            await seed.ExecuteNonQueryAsync();
        }
        await SaveAsync("home-old-" + id, "too_early", execution, latest with
        {
            SnapshotId = earlier, Cutoff = cutoff.AddDays(-1), Status = DecisionEffectStatus.TooEarly, Direction = null,
            Baseline = 10m, Observed = null, EstimatedChange = null, TargetMet = null, Guardrail = null,
            Method = null, TargetQueryId = "query-home-unverified", EstimateUnit = null, AttributionConfidence = null
        }, actual);
        var historicalCards = await service.ReadSummariesAsync(actor, projection, [stored], default);
        check(historicalCards[id] is { MeasurementState: "assessment_unavailable", Latest.Outcome: "too_early",
                Baseline: null, Observed: null, Unit: null } &&
            await service.ReadAsync(actor, id, projection, null, default) is
                { MeasurementState: "assessment_unavailable", Latest.Outcome: "too_early", Selected.Chart.Baseline: null },
            "An earlier assessment retains its outcome and withholds a value from a run without verification.");
        await SaveAsync("home-new-" + id, "improved", execution, latest, actual.AddHours(1));
        await SaveAsync("home-alternate-" + id, "worsened", execution, latest with
        {
            SnapshotId = alternate, Direction = EffectDirection.Worsened
        }, actual.AddHours(2));
        await SaveAsync("home-wrong-execution-" + id, "no_change", Guid.NewGuid(), latest with
        {
            Direction = EffectDirection.NoChange
        }, actual.AddHours(3));

        var read = await service.ReadAsync(actor, id, projection, null, default);
        check(read is { Availability: "available", Latest.Outcome: "improved", History: [_, { Outcome: "too_early" }],
            Selected: { Target.Comparison: DecisionMetricComparison.GreaterThan, TargetMet: true,
                Guardrail.Comparison: DecisionMetricComparison.LessThan, GuardrailBreached: false,
                ObservedChange: "7", EstimatedEffect: "3", Confidence: "limited",
                Confounders: [{ Kind: "decision", Reference: null, DetailsAvailability: "withheld" }],
                Chart: { Unit: "count", DefinitionId: "fixture-def", AggregateAvailability: "available",
                    ObservationCoverage: "partial", Observations: [{ Value: "13" }, { Value: "17" }] } } } &&
            read.Selected.BaselineWindow == new DecisionImpactWindow(startsOn.AddDays(-3), startsOn.AddDays(-1)) &&
            read.Selected.MeasurementWindow == new DecisionImpactWindow(startsOn, cutoff),
            "Impact preserves exact windows, compatible dated evidence, strict comparisons and separate effect estimates.");
        check(await service.ReadAsync(actor, id, projection, "home-old-" + id, default) is
            { Latest.Outcome: "improved", Selected: { Assessment.Outcome: "too_early",
                Chart.AggregateAvailability: "unavailable", Chart.Observations.Count: 0 } } &&
            await service.ReadAsync(actor, id, projection, "home-alternate-" + id, default) is
                { Latest.Outcome: "improved", Availability: "unavailable", Selected: null },
            "Exact historical assessment selection cannot read an alternate snapshot or replace the latest outcome.");
        check(await service.ReadAsync(assignee, id, projection, null, default) is
            { Availability: "withheld", History.Count: 0, ScopeId: null, MeasurementAnchor: null, Selected: null },
            "Assignment-only visibility cannot expose measurement or analytical evidence.");
        var cards = await service.ReadSummariesAsync(actor, projection, [stored], default);
        var assigneeCards = await service.ReadSummariesAsync(assignee, projection, [stored], default);
        check(cards[id] is { Availability: "available", MeasurementState: "assessed", Latest.Outcome: "improved",
                TargetKpiId: "KPI", TargetLabel: not null, Unit: "count", Baseline: "10", Observed: "17",
                TargetValue: "15", ObservedChange: "7", TargetMet: true } &&
            cards[id].Latest == read?.Latest && cards[id].TargetLabel == read?.Selected?.Target.Label &&
            cards[id].ObservedChange == read?.Selected?.ObservedChange && cards[id].ObservedChange != read?.Selected?.EstimatedEffect &&
            assigneeCards[id] is { Availability: "withheld", Latest: null, TargetKpiId: null, TargetValue: null, Observed: null },
            "The batched card matches the selected assessment and separates observed change from the effect estimate.");
        if (OpenApiWireChecks.Enabled)
        {
            check(OpenApiWireChecks.Matches("DecisionImpactResponse", read) &&
                OpenApiWireChecks.Matches("DecisionImpactListState", cards[id]),
                "The authorized impact detail and card conform to web-v1.");
        }
        var incompatibleCriterion = criterion with { Target = criterion.Target with { DefinitionId = "different-definition" } };
        var incompatible = stored with
        {
            Review = stored.Review with { Card = card with { Criterion = incompatibleCriterion } }
        };
        check((await service.ReadSummariesAsync(actor, projection, [incompatible], default))[id] is
            { Latest.Outcome: "improved", Unit: null, Baseline: null, Observed: null, TargetMet: null },
            "A verified run for a different definition cannot supply comparable card values.");
        var insufficient = latest with
        {
            Status = DecisionEffectStatus.InsufficientData, Direction = null, Observed = null, TargetMet = null,
            EstimatedChange = null, EstimateUnit = null, Method = null
        };
        await SaveAsync("home-insufficient-" + id, "insufficient_data", execution, insufficient, actual.AddHours(4));
        check((await service.ReadSummariesAsync(actor, projection, [stored], default))[id] is
            { Availability: "available", MeasurementState: "assessed", Latest.Outcome: "insufficient_data", Unit: "count",
                Baseline: "10", Observed: null, ObservedChange: null, TargetMet: null },
            "A recorded insufficient-data assessment can retain its verified baseline and leaves missing values null.");

        foreach (var (suffix, queryId) in new (string, string?)[] { ("absent", null), ("unavailable-query", "query-team") })
        {
            await SaveAsync($"home-{suffix}-{id}", "improved", execution,
                latest with { TargetQueryId = queryId }, actual.AddHours(suffix == "absent" ? 5 : 6));
            var cardWithoutEvidence = (await service.ReadSummariesAsync(actor, projection, [stored], default))[id];
            var detailWithoutEvidence = await service.ReadAsync(actor, id, projection, null, default);
            check(cardWithoutEvidence is { Latest.Outcome: "improved", TargetKpiId: "KPI", TargetValue: "15",
                    TargetLabel: null, Unit: null, Baseline: null, Observed: null, ObservedChange: null, TargetMet: null } &&
                detailWithoutEvidence is { Latest.Outcome: "improved",
                    Selected: { Chart: { Baseline: null, After: null, AggregateAvailability: "unavailable" },
                        ObservedChange: null, EstimatedEffect: null, TargetMet: null } },
                $"Evidence type {suffix} leaves comparable card and detail values unavailable.");
        }

        async Task SaveAsync(string assessmentId, string outcome, Guid executionId, EffectAssessment assessment,
            DateTimeOffset recordedAt)
        {
            await using var command = fixture.CreateCommand("""
                INSERT INTO decision_follow_up.effect_assessments
                    (assessment_id,decision_id,execution_ref,scope_id,snapshot_id,evaluated_through,status,assessment,recorded_at)
                VALUES (@id,@decision,@execution,'ORG',@snapshot,@cutoff,@status,@assessment,@recorded)
                """);
            command.Parameters.AddWithValue("id", assessmentId);
            command.Parameters.AddWithValue("decision", id);
            command.Parameters.AddWithValue("execution", executionId.ToString());
            command.Parameters.AddWithValue("snapshot", assessment.SnapshotId);
            command.Parameters.AddWithValue("cutoff", assessment.Cutoff);
            command.Parameters.AddWithValue("status", outcome);
            command.Parameters.AddWithValue("assessment", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(assessment));
            command.Parameters.AddWithValue("recorded", recordedAt);
            await command.ExecuteNonQueryAsync();
        }
    }
}
