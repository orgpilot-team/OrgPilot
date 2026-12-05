using OrgPilot.BackgroundWorker.Modules.Intake;
using OrgPilot.BackgroundWorker.Modules.Kpi;

namespace OrgPilot.BackgroundWorker.Modules.DecisionEffects;

public static class DecisionEffectEvaluator
{
    // Business time and all KPI series are supplied by the pinned Worker context.
    public static EffectAssessment Evaluate(DecisionEffectPlan plan, string snapshotId, string projectionHash,
        DateOnly cutoff, IReadOnlyDictionary<string, KpiRun> runsByDefinition, EffectComparisonContext context)
    {
        if (string.IsNullOrWhiteSpace(plan.DecisionId) || plan.MeasurementDays is < 3 or > 5 ||
            !Enum.IsDefined(plan.Target.Comparison) || !Enum.IsDefined(plan.Guardrail.Comparison))
        {
            throw new InvalidDataException("Decision effect requires a confirmed criterion and a three-to-five-day window.");
        }

        var first = plan.MeasurementStartsOn;
        var last = first.AddDays(plan.MeasurementDays - 1);
        var baselineStarts = first.AddDays(-plan.MeasurementDays);
        var target = Read(plan.Target);
        var guardrail = Read(plan.Guardrail);
        var confounders = context.ConfounderRefs.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var result = new EffectAssessment(plan.DecisionId, snapshotId, cutoff, first, last,
            DecisionEffectStatus.TooEarly, null, null, target?.Run.QueryId, null, null, null, null,
            null, [], confounders, null, null, null, CheckGuardrail());
        if (cutoff < last)
        {
            return result;
        }

        var before = target is null ? null : Window(target, baselineStarts, plan.MeasurementDays);
        var after = target is null ? null : Window(target, first, plan.MeasurementDays);
        var baseline = before?.Average();
        var observed = after?.Average();
        result = result with
        {
            TargetMet = observed is { } value ? Meets(value, plan.Target.Limit, plan.Target.Comparison) : null,
            Baseline = baseline,
            Observed = observed
        };

        if (target is null || before is null || after is null || baseline is null || observed is null)
        {
            return result with { Status = DecisionEffectStatus.InsufficientData, Limitation = "incomplete-kpi-window" };
        }

        if (!context.Checked)
        {
            return result with { Status = DecisionEffectStatus.InsufficientData, Limitation = "comparison-context-unavailable" };
        }

        if (confounders.Length == 0)
        {
            return Estimate(result, observed.Value - baseline.Value, target.Run.Unit,
                EffectEstimationMethod.BeforeAfter, "before-after-without-recorded-confounders", null, plan.Target.Comparison);
        }

        if (context.Workload is { } workload && IsPinned(workload.Run) && !SameSeries(target, workload) &&
            Window(workload, baselineStarts, plan.MeasurementDays) is { } beforeLoad &&
            Window(workload, first, plan.MeasurementDays) is { } afterLoad &&
            beforeLoad.All(value => value > 0) && afterLoad.All(value => value > 0))
        {
            var normalizedBefore = before.Zip(beforeLoad, (value, load) => value / load).Average();
            var normalizedAfter = after.Zip(afterLoad, (value, load) => value / load).Average();
            return Estimate(result, normalizedAfter - normalizedBefore, $"{target.Run.Unit}/{workload.Run.Unit}",
                EffectEstimationMethod.WorkloadNormalized, "positive-daily-workload-and-comparable-rates",
                workload.Run.QueryId, plan.Target.Comparison);
        }

        if (context.UntreatedComparable is { } comparable && IsPinned(comparable.Run) && !SameSeries(target, comparable) &&
            target.Run.Unit == comparable.Run.Unit &&
            Window(comparable, baselineStarts, plan.MeasurementDays) is { } beforeControl &&
            Window(comparable, first, plan.MeasurementDays) is { } afterControl)
        {
            var change = observed.Value - baseline.Value - (afterControl.Average() - beforeControl.Average());
            return Estimate(result, change, target.Run.Unit, EffectEstimationMethod.ComparableCase,
                "comparable-untreated-series-with-parallel-trends-assumption", comparable.Run.QueryId, plan.Target.Comparison);
        }

        return result with { Status = DecisionEffectStatus.NotIsolatable, Limitation = "insufficient-adjustment-evidence" };

        bool IsPinned(KpiRun run) => run.SnapshotId == snapshotId && run.ProjectionHash == projectionHash &&
            !string.IsNullOrWhiteSpace(run.QueryId) && run.ResultHash == IntakeFingerprint.Of(run.Points);

        EffectSeries? Read(EffectCriterion criterion) =>
            runsByDefinition.TryGetValue(criterion.DefinitionId, out var run) &&
                run.DefinitionId == criterion.DefinitionId && IsPinned(run)
                ? new(run, criterion.Dimension)
                : null;

        GuardrailAssessment? CheckGuardrail()
        {
            if (guardrail is null || cutoff < first || DayValue(guardrail, cutoff) is not { } actual)
            {
                return null;
            }

            return new(guardrail.Run.KpiId, guardrail.Run.DefinitionId, guardrail.Run.QueryId, cutoff,
                actual, plan.Guardrail.Limit, !Meets(actual, plan.Guardrail.Limit, plan.Guardrail.Comparison));
        }
    }

    private static EffectAssessment Estimate(EffectAssessment result, decimal change, string unit,
        EffectEstimationMethod method, string assumption, string? queryId, EffectComparison comparison)
    {
        var beneficialChange = comparison is EffectComparison.LessThan or EffectComparison.AtMost ? -change : change;
        return result with
        {
            Status = DecisionEffectStatus.Evaluated,
            Direction = beneficialChange > 0 ? EffectDirection.Improved :
                beneficialChange < 0 ? EffectDirection.Worsened : EffectDirection.NoChange,
            EstimatedChange = change,
            EstimateUnit = unit,
            Method = method,
            Assumptions = [assumption],
            AttributionConfidence = "limited",
            AdjustmentQueryId = queryId
        };
    }

    private static decimal[]? Window(EffectSeries series, DateOnly start, int count)
    {
        var values = new decimal[count];
        for (var index = 0; index < count; index++)
        {
            if (DayValue(series, start.AddDays(index)) is not { } value)
            {
                return null;
            }

            values[index] = value;
        }

        return values;
    }

    private static decimal? DayValue(EffectSeries series, DateOnly date)
    {
        var rows = series.Run.Points.Where(point => point.Date == date && point.Dimension == series.Dimension).Take(2).ToArray();
        return rows is [{ Status: "available", Value: { } value }] ? value : null;
    }

    private static bool SameSeries(EffectSeries first, EffectSeries second) =>
        first.Run.QueryId == second.Run.QueryId && first.Dimension == second.Dimension;

    private static bool Meets(decimal value, decimal limit, EffectComparison comparison) => comparison switch
    {
        EffectComparison.GreaterThan => value > limit,
        EffectComparison.AtLeast => value >= limit,
        EffectComparison.LessThan => value < limit,
        EffectComparison.AtMost => value <= limit,
        _ => throw new InvalidDataException("The confirmed criterion has an unsupported comparison.")
    };
}
