import type { DecisionAssessmentSummary, DecisionImpactResponse, DecisionWorkItem } from '../../../shared/api/account-contract.ts'
import type {
  CriterionStatus, DecisionImpactEntry, ImpactOutcome, ImpactMeasurementState, TargetKpi,
} from '../components/decision-impact/DecisionImpactItem'
import { comparisons } from './home-decisions.ts'

export function chartNumber(value: number | string | null | undefined) {
  return value != null && Number.isFinite(Number(value)) ? Number(value) : null
}

export function impactChartData(kpi: TargetKpi, measurementStart: string | null) {
  const start = Date.parse(kpi.chartStart ?? measurementStart ?? '')
  const trend = (kpi.observations ?? []).map(({ date, value }) => ({
    date, timestamp: Date.parse(date), value: chartNumber(value), reading: value,
  })).filter(({ timestamp }) => Number.isFinite(timestamp)).sort((a, b) => a.timestamp - b.timestamp)
  const hasTrend = Number.isFinite(start) && new Set(trend.filter(({ value }) => value !== null)
    .map(({ timestamp }) => timestamp)).size >= 2
  const baseline = chartNumber(kpi.baseline)
  const observed = chartNumber(kpi.observed)
  if (!kpi.unit || (!hasTrend && (kpi.aggregateAvailable === false || baseline === null || observed === null))) return null

  const points: [number, number | null][] = []
  const day = 86_400_000
  if (hasTrend) {
    for (const [index, row] of trend.entries()) {
      const previous = trend[index - 1]
      if (previous && row.timestamp - previous.timestamp > day) {
        // A null only breaks the drawn line. It adds no row to the evidence table.
        points.push([previous.timestamp + day, null])
      }
      points.push([row.timestamp, row.value])
    }
  }
  return { start, hasTrend, trend, points, baseline, observed }
}

function outcomeOf(value: string): ImpactOutcome {
  if (value === 'improved' || value === 'worsened' || value === 'no_change' || value === 'too_early' ||
    value === 'not_isolatable' || value === 'insufficient_data') return value
  throw new Error('Unknown decision assessment outcome')
}

function stateOf(value: string): ImpactMeasurementState {
  if (value === 'awaiting_execution' || value === 'awaiting_measurement' || value === 'assessed' ||
    value === 'assessment_unavailable' || value === 'unavailable' || value === 'withheld') return value
  throw new Error('Unknown decision measurement state')
}

function currentOutcome(state: ImpactMeasurementState, latest: DecisionAssessmentSummary | null): DecisionImpactEntry['outcome'] {
  if (state === 'assessed' && latest) return outcomeOf(latest.outcome)
  return state === 'assessed' || state === 'withheld' ? 'unavailable' : state
}

function criterionResult(value: boolean | null, state: ImpactMeasurementState): CriterionStatus {
  if (value !== null) return value ? 'met' : 'unmet'
  return state === 'awaiting_measurement' || state === 'awaiting_execution' ? 'pending' : 'unavailable'
}

function days(count: number | string | undefined) {
  return count === undefined ? null : `${new Intl.NumberFormat('fa-IR').format(Number(count))} روز`
}

export function mapImpactCard(item: DecisionWorkItem): DecisionImpactEntry | null {
  const impact = item.homeImpact
  if (!impact || item.status !== 'Confirmed' || item.action === null || impact.measurementState === 'withheld' ||
    impact.availability === 'withheld') return null
  const state = stateOf(impact.measurementState)
  const criterion = item.criterion
  return {
    id: item.id, title: item.action, scope: impact.scopeId,
    outcome: currentOutcome(state, impact.latest), measurementState: state,
    execution: impact.measurementAnchor ? 'Executed' : state === 'awaiting_execution' ? 'InProgress' : null,
    latestAssessmentId: impact.latest?.id,
    recordedOutcome: impact.latest ? outcomeOf(impact.latest.outcome) : undefined,
    assessmentSnapshotId: impact.latest?.snapshot.id,
    measurement: {
      start: impact.measurementAnchor, period: days(criterion?.measurementDays), latest: impact.latest?.evaluatedThrough ?? null,
      baselineWindow: null, postWindow: null,
    },
    kpi: {
      id: impact.targetKpiId, name: impact.targetLabel ?? impact.targetKpiId, unit: impact.unit, direction: null,
      baseline: impact.baseline, observed: impact.observed,
      target: criterion ? { operator: comparisons[criterion.target.comparison], threshold: impact.targetValue } : null,
      change: impact.observedChange === null ? null : { value: impact.observedChange, unit: impact.unit },
      achievement: criterionResult(impact.targetMet, state),
    },
    guardrail: null, methodology: null, history: [],
  }
}

export function mapImpactDetails(card: DecisionImpactEntry, value: DecisionImpactResponse): DecisionImpactEntry {
  const { selected } = value
  const state = stateOf(value.measurementState)
  const latest = value.latest
  // The drawer can be opened after the execution or access has changed. Use its read for every detail field.
  const base: DecisionImpactEntry = {
    id: card.id, title: card.title, scope: value.scopeId,
    outcome: currentOutcome(state, latest), measurementState: state,
    execution: value.measurementAnchor ? 'Executed' : state === 'awaiting_execution' ? 'InProgress' : null,
    recordedOutcome: latest ? outcomeOf(latest.outcome) : undefined,
    latestAssessmentId: latest?.id,
    assessmentId: selected?.assessment.id, assessmentSnapshotId: selected?.assessment.snapshot.id,
    availability: value.availability, historyCoverage: value.historyCoverage,
    measurement: {
      start: value.measurementAnchor, latest: latest?.evaluatedThrough ?? null,
      period: days(selected?.measurementDays ?? value.criterion?.measurementDays),
      baselineWindow: selected ? { from: selected.baselineWindow.from, to: selected.baselineWindow.through } : null,
      postWindow: selected ? { from: selected.measurementWindow.from, to: selected.measurementWindow.through } : null,
    },
    history: value.history.map(item => ({
      id: item.id, snapshotId: item.snapshot.id, date: item.evaluatedThrough, recordedAt: item.recordedAt,
      outcome: outcomeOf(item.outcome), observed: null, explanation: null,
    })),
    kpi: {
      id: value.criterion?.target.kpiId ?? null, name: value.criterion?.target.kpiId ?? null, unit: null, direction: null,
      baseline: null, observed: null, change: null, achievement: criterionResult(null, state),
      target: value.criterion ? { operator: comparisons[value.criterion.target.comparison], threshold: value.criterion.target.value } : null,
    },
    guardrail: value.criterion ? {
      name: value.criterion.guardrail.kpiId, unit: null,
      condition: { operator: comparisons[value.criterion.guardrail.comparison], threshold: value.criterion.guardrail.value },
      observed: null, compliance: criterionResult(null, state),
    } : null,
    methodology: null,
  }
  if (!selected) return base

  const { target, guardrail, chart } = selected
  return {
    ...base,
    recordedOutcome: outcomeOf(selected.assessment.outcome),
    kpi: {
      id: target.kpiId, name: target.label ?? target.kpiId, unit: target.unit,
      direction: String(target.direction) === '1' ? 'higher' : String(target.direction) === '-1' ? 'lower' : null,
      baseline: chart.baseline, observed: chart.after,
      target: { operator: comparisons[target.comparison], threshold: target.limit },
      change: selected.observedChange === null ? null : { value: selected.observedChange, unit: target.unit },
      achievement: criterionResult(selected.targetMet, selected.assessment.outcome === 'too_early' ? 'awaiting_measurement' : 'assessed'),
      chartTarget: chart.target, chartStart: chart.measurementStartsOn, aggregateAvailable: chart.aggregateAvailability === 'available',
      observations: chart.queryId && chart.definitionId && chart.unit && chart.observationCoverage !== 'unavailable'
        ? chart.observations : [],
    },
    guardrail: {
      name: guardrail.label ?? guardrail.kpiId, unit: guardrail.unit,
      condition: { operator: comparisons[guardrail.comparison], threshold: guardrail.limit },
      observed: selected.guardrailObservation, observedOn: selected.guardrailObservedOn,
      compliance: criterionResult(selected.guardrailBreached === null ? null : !selected.guardrailBreached,
        selected.assessment.outcome === 'too_early' ? 'awaiting_measurement' : 'assessed'),
    },
    methodology: {
      method: selected.method, evidence: selected.evidenceQueryIds.join('، ') || null,
      coverage: chart.observationCoverage, limitations: selected.limitation, isolation: null,
      confidence: selected.confidence, assumptions: selected.assumptions,
      confounders: selected.confounders.map(item => ({ kind: item.kind, reference: item.reference, withheld: item.detailsAvailability === 'withheld' })),
      estimatedEffect: selected.estimatedEffect === null ? null : { value: selected.estimatedEffect, unit: selected.estimateUnit },
    },
  }
}
