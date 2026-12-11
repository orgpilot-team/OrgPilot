import type {
  DashboardDatesResponse, DashboardHistoryResponse, DashboardPeriodComparison,
  DashboardSalesTarget, EvidenceSnapshot, WorkflowStateResponse,
} from './account-contract.ts'
import { validateComponent } from './contract-validation.ts'

// These readers bind schema-valid responses to an independently selected, authorized
// request. They do not grant access or implement KPI calculations.
export type DashboardExpectation = Readonly<{
  snapshot: EvidenceSnapshot
  scopeId: string
  cutoff: string
}>
type Range = Readonly<{ from: string; through: string }>
export type HistoryExpectation = DashboardExpectation & Range & Readonly<{
  measure: string
  dimensionType: string | null
  dimensionValue: string | null
  limit: number
  beforePeriod?: string | null
  afterDimensionValue?: string | null
}>
export type ComparisonExpectation = DashboardExpectation & Range & Readonly<{ measure: string }>

const exactDecimal = /^-?(?:0|[1-9]\d*)(?:\.\d+)?$/
const dayMs = 86_400_000
const encoder = new TextEncoder()
const text = (value: string | null): value is string => typeof value === 'string' && value.trim().length > 0
const decimal = (value: string | null): value is string => text(value) && value.length <= 64 && exactDecimal.test(value)
const day = (value: string) => Date.parse(value + 'T00:00:00Z') / dayMs
const whole = (value: string | number): number => Number(value)
const rangeMatches = (value: Range, expected: Range) =>
  value.from === expected.from && value.through === expected.through && value.from <= value.through
const sameSnapshot = (left: EvidenceSnapshot, right: EvidenceSnapshot) =>
  text(right.id) && left.id === right.id && left.organizationVersion === right.organizationVersion &&
  left.policyVersion === right.policyVersion
const scopeMatches = (value: { snapshot: EvidenceSnapshot; scopeId: string }, expected: DashboardExpectation) =>
  text(expected.scopeId) && value.scopeId === expected.scopeId && sameSnapshot(value.snapshot, expected.snapshot)
const pinned = (value: { snapshot: EvidenceSnapshot; scopeId: string; cutoff: string }, expected: DashboardExpectation) =>
  scopeMatches(value, expected) && value.cutoff === expected.cutoff
const sources = (ids: readonly string[]) => ids.length > 0 &&
  ids.every(text) && new Set(ids).size === ids.length
const allowedOutcome = (outcome: string) => outcome === 'available' || outcome === 'data_unavailable'

// PostgreSQL COLLATE "C" orders UTF-8 bytes, not UTF-16 code units.
function ordinal(left: string, right: string): number {
  const a = encoder.encode(left), b = encoder.encode(right)
  for (let i = 0; i < Math.min(a.length, b.length); i++) {
    if (a[i] !== b[i]) return a[i] - b[i]
  }
  return a.length - b.length
}
function follows(period: string, dimension: string | null, before: string, after: string | null): boolean {
  return period < before || period === before && ordinal(dimension ?? '', after ?? '') > 0
}

export function readDashboardDates(value: unknown, expected: DashboardExpectation & Range): DashboardDatesResponse | null {
  if (!validateComponent('DashboardDatesResponse', value)) return null
  const result = value as DashboardDatesResponse
  if (!scopeMatches(result, expected) || !rangeMatches(result, expected) ||
      result.through > expected.cutoff || day(result.through) - day(result.from) > 30 || result.dates.length > 31) return null
  for (let i = 0; i < result.dates.length; i++) {
    const entry = result.dates[i]
    if (!text(entry.snapshot.id) || !text(entry.snapshot.organizationVersion) ||
        entry.snapshot.policyVersion !== expected.snapshot.policyVersion ||
        entry.dataThrough < result.from || entry.dataThrough > result.through ||
        i > 0 && entry.dataThrough >= result.dates[i - 1].dataThrough ||
        !(entry.versionKind === 'as_reported' && entry.restatementReason === null ||
          entry.versionKind === 'restated' && text(entry.restatementReason))) return null
  }
  return result
}

export function readDashboardHistory(value: unknown, expected: HistoryExpectation): DashboardHistoryResponse | null {
  if (!validateComponent('DashboardHistoryResponse', value)) return null
  const result = value as DashboardHistoryResponse
  if (!pinned(result, expected) || !rangeMatches(result, expected) || !text(result.queryId) || result.through > result.cutoff ||
      !Number.isInteger(expected.limit) || expected.limit < 1 || expected.limit > 31 ||
      result.points.length > expected.limit || !allowedOutcome(result.outcome) ||
      (result.outcome === 'available') !== (result.points.length > 0)) return null
  const ids = new Set<string>()
  let before = expected.beforePeriod ?? null
  let after = expected.afterDimensionValue ?? null
  for (const point of result.points) {
    if (point.scopeId !== expected.scopeId || point.measure !== expected.measure ||
        point.period < result.from || point.period > result.through ||
        point.dimensionType !== expected.dimensionType ||
        (point.dimensionType === null ? point.dimensionValue !== null : !text(point.dimensionValue)) ||
        (expected.dimensionValue !== null && point.dimensionValue !== expected.dimensionValue) ||
        !decimal(point.value) || !text(point.id) || ids.has(point.id) ||
        !text(point.sourceQueryId) || !text(point.definitionId) || !text(point.unit) ||
        before !== null && !follows(point.period, point.dimensionValue, before, after)) return null
    ids.add(point.id)
    before = point.period
    after = point.dimensionValue
  }
  if (result.truncated ? result.points.length !== expected.limit ||
      result.nextBeforePeriod !== before || result.nextAfterDimensionValue !== after
    : result.nextBeforePeriod !== null || result.nextAfterDimensionValue !== null) return null
  return result
}

export function readDashboardComparison(value: unknown, expected: ComparisonExpectation): DashboardPeriodComparison | null {
  if (!validateComponent('DashboardPeriodComparison', value)) return null
  const result = value as DashboardPeriodComparison
  const count = day(result.current.through) - day(result.current.from) + 1
  if (!pinned(result, expected) || result.measure !== expected.measure ||
      !rangeMatches(result.current, expected) || result.current.through > result.cutoff ||
      count < 1 || count > 31 || day(result.previous.through) !== day(result.current.from) - 1 ||
      day(result.previous.through) - day(result.previous.from) + 1 !== count) return null
  for (const window of [result.current, result.previous]) {
    const observed = whole(window.observedDays)
    if (whole(window.expectedDays) !== count || observed < 0 || observed > count ||
        (observed === 0 ? window.sourceQueryIds.length !== 0 : !sources(window.sourceQueryIds))) return null
  }
  if (result.outcome === 'available') {
    if (!text(result.definitionId) || !text(result.unit) ||
        !decimal(result.current.value) || !decimal(result.previous.value) || !decimal(result.difference) ||
        [result.current, result.previous].some(window => whole(window.observedDays) !== count)) return null
    const method = result.method
    if (!(count === 1 && method === 'observed_value' ||
        count > 1 && ['sum_daily_counts', 'period_end_snapshot', 'sum_exact_revenue',
          'registered_population', 'registered_month_to_date'].includes(method ?? '') ||
        count === 7 && method === 'registered_rolling_7d' ||
        count === 30 && method === 'registered_rolling_30d')) return null
  } else if (result.current.value !== null || result.previous.value !== null || result.difference !== null ||
      result.method !== null || result.definitionId !== null || result.unit !== null) return null
  return result
}

export function readDashboardSalesTarget(value: unknown, expected: DashboardExpectation): DashboardSalesTarget | null {
  if (!validateComponent('DashboardSalesTarget', value)) return null
  const result = value as DashboardSalesTarget
  if (!pinned(result, expected)) return null
  return (result.outcome === 'available'
    ? decimal(result.netRevenueMillionToman) && decimal(result.proportionalTargetAttainmentPct) && sources(result.sourceQueryIds)
    : result.netRevenueMillionToman === null && result.proportionalTargetAttainmentPct === null &&
      result.sourceQueryIds.length === 0) ? result : null
}

export function readWorkflowState(value: unknown, expected: DashboardExpectation): WorkflowStateResponse | null {
  if (!validateComponent('WorkflowStateResponse', value)) return null
  const result = value as WorkflowStateResponse
  if (!pinned(result, expected) || !allowedOutcome(result.outcome) ||
      (result.outcome === 'available') !== (result.stages.length > 0)) return null
  const keys = new Set<string>()
  for (const stage of result.stages) {
    const key = JSON.stringify([stage.workflowId, whole(stage.stage)])
    if (!text(stage.workflowId) || whole(stage.stage) < 0 || keys.has(key) ||
        stage.period > result.cutoff ||
        [stage.withinSla, stage.slaPopulation, stage.backlog].some(n => n !== null && whole(n) < 0) ||
        stage.withinSla !== null && stage.slaPopulation !== null && whole(stage.withinSla) > whole(stage.slaPopulation) ||
        stage.medianHours !== null && !decimal(stage.medianHours)) return null
    keys.add(key)
  }
  return result
}
