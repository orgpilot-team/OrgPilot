using OrgPilot.BackgroundWorker.Modules.DecisionEffects;
using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;

namespace OrgPilot.Acceptance;

internal static class DecisionEffectChecks
{
    internal static void Run()
    {
        var passed = 0;
        var first = new DateOnly(2026, 8, 12);
        var last = first.AddDays(2);
        var plan = new DecisionEffectPlan("decision-1", first, 3,
            new("target", null, 20, EffectComparison.AtLeast), new("guardrail", null, 5, EffectComparison.AtMost));
        var source = new Dictionary<string, KpiRun>
        {
            ["target"] = Series("target", "orders", 10, 20).Run,
            ["guardrail"] = Series("guardrail", "minutes", 3, 6).Run
        };
        var clean = new EffectComparisonContext(true, [], null, null);

        var early = Evaluate(first, clean);
        Check(early is { Status: DecisionEffectStatus.TooEarly, Direction: null, Observed: null, Guardrail.Breached: true }
            && early.Guardrail.ObservedOn == first, "Early follow-up evaluates the current guardrail without reading future KPI points");

        var measured = Evaluate(last, clean);
        Check(measured is { Status: DecisionEffectStatus.Evaluated, Method: EffectEstimationMethod.BeforeAfter,
            Direction: EffectDirection.Improved, Baseline: 10, Observed: 20, EstimatedChange: 10,
            TargetMet: true, AttributionConfidence: "limited" }, "Unconfounded windows measure target attainment and direction");

        var normalized = Evaluate(last, new(true, ["campaign"], Series("workload", "staff", 1, 2), null));
        Check(normalized is { Method: EffectEstimationMethod.WorkloadNormalized, Direction: EffectDirection.NoChange,
            EstimatedChange: 0, TargetMet: true, AdjustmentQueryId: "workload-query", EstimateUnit: "orders/staff" },
            "Workload normalization separates the normalized effect from the raw target outcome");

        var comparable = Evaluate(last, new(true, ["campaign"], Series("zero-load", "staff", 0, 2),
            Series("comparable", "orders", 5, 17)));
        Check(comparable is { Method: EffectEstimationMethod.ComparableCase, Direction: EffectDirection.Worsened,
            EstimatedChange: -2, AdjustmentQueryId: "comparable-query" },
            "An eligible comparable case can isolate an adjusted estimate when workloads cannot");

        var unisolatable = Evaluate(last, new(true, ["campaign"], null, new(source["target"], null)));
        Check(unisolatable is { Status: DecisionEffectStatus.NotIsolatable, Direction: null, EstimatedChange: null,
            TargetMet: true, Limitation: "insufficient-adjustment-evidence" },
            "An untreated comparison cannot reuse the treatment series or claim no change");

        var uncheckedContext = Evaluate(last, clean with { Checked = false });
        Check(uncheckedContext is { Status: DecisionEffectStatus.InsufficientData, Direction: null,
            Limitation: "comparison-context-unavailable" }, "Missing confounder context cannot authorize a before-after estimate");

        var decreased = plan with { Target = plan.Target with { Comparison = EffectComparison.AtMost } };
        Check(DecisionEffectEvaluator.Evaluate(decreased, "snapshot", "projection", last, source, clean)
            .Direction == EffectDirection.Worsened, "A lower-is-better KPI uses the confirmed comparison direction");

        var changed = source["target"] with { ProjectionHash = "different-projection" };
        source["target"] = changed;
        Check(Evaluate(last, clean) is { Status: DecisionEffectStatus.InsufficientData, TargetMet: null,
            Guardrail.Breached: true }, "Out-of-snapshot target evidence fails closed while the eligible guardrail is preserved");

        Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");
        return;

        EffectAssessment Evaluate(DateOnly cutoff, EffectComparisonContext comparison) =>
            DecisionEffectEvaluator.Evaluate(plan, "snapshot", "projection", cutoff, source, comparison);

        EffectSeries Series(string id, string unit, decimal before, decimal after)
        {
            var points = Enumerable.Range(-3, 6).Select(day => new KpiPoint(first.AddDays(day), null,
                day < 0 ? before : after)).ToArray();
            return new(new(id + "-query", "snapshot", id, id, unit, null, "projection", "", points,
                IntakeFingerprint.Of(points)), null);
        }

        void Check(bool result, string name)
        {
            if (!result)
            {
                throw new InvalidDataException("Decision effect check failed: " + name);
            }

            passed++;
            Console.WriteLine("PASS " + name);
        }
    }
}
