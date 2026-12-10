import reference from './scoped-reference-data.json' with { type: 'json' }
import type { AnalyticalSnapshot, KpiResult, ScopeEntry } from '../analytics/dashboard-analytics-model'
import { isMissingKpiStatus } from '../analytics/dashboard-api-validation.ts'
import { dashboardRanges } from '../analytics/scoped-dashboard-model.ts'
import type { KpiEvaluation, KpiGroup, ScopedDashboardData, ScopedMetric } from '../analytics/scoped-dashboard-model'
import { dashboardTrendSeries } from './dashboard-trend-fixture.ts'

type ScopeLink = { id: string; parentId: string | null }
type EffectiveScopeLink = ScopeLink & { effectiveFrom?: string }
type MetricId = keyof typeof reference.definitions
type Definition = typeof reference.definitions[MetricId]
type ReferenceRow = { date: string; values: Partial<Record<MetricId, string>> }

const groupsByScope: Readonly<Record<string, readonly KpiGroup[]>> = {
  U_SAL: [
    { label: 'عملکرد فروش', metricIds: ['K_SAL_B2C_REV', 'K_SAL_CONV'] },
    { label: 'عملکرد پرداخت', metricIds: ['K_SAL_PAYFAIL'] },
  ],
  U_OPS: [{ label: 'آماده‌سازی و تحویل', metricIds: ['K_OPS_ONTIME', 'K_OPS_PICK_MED'] }],
  U_SUP: [
    { label: 'کیفیت خدمات', metricIds: ['K_SUP_FRT_MED', 'K_SUP_CSAT'] },
    { label: 'حجم کار', metricIds: ['K_SUP_TICKETS', 'K_SUP_BACKLOG'] },
  ],
}

const holidays = new Set(reference.holidays)
const metricIds = Object.keys(reference.definitions) as MetricId[]
const historyOverrides: Readonly<Record<string, readonly ReferenceRow[]>> = reference.historyOverrides
const marketplaceStart = reference.organization.find(({ id }) => id === 'T_MKT')?.effectiveFrom

export function permitsScope(links: readonly ScopeLink[], root: string, scope: string) {
  const parents = new Map(links.map(({ id, parentId }) => [id, parentId]))
  if (parents.size !== links.length || !parents.has(root)) return false

  const visited = new Set<string>()
  let node: string | null = scope
  while (node !== null && parents.has(node) && !visited.has(node)) {
    if (node === root) return true
    visited.add(node)
    node = parents.get(node) ?? null
  }
  return false
}

export function effectiveScopeLinks(links: readonly ScopeLink[], root: string, referenceDate: string,
  historicalLinks: readonly EffectiveScopeLink[] = reference.organization): ScopeLink[] {
  if (!permitsScope(links, root, root)) return []
  return [
    { id: root, parentId: null },
    ...historicalLinks.filter(({ id, effectiveFrom }) =>
      id !== root && (!effectiveFrom || effectiveFrom <= referenceDate) && permitsScope(links, root, id))
      .map(({ id, parentId }) => ({ id, parentId })),
  ]
}

function authorizedChildren(links: readonly ScopeLink[], scopeId: string): ScopeEntry[] {
  const childIds = new Set(links.filter(({ parentId }) => parentId === scopeId).map(({ id }) => id))
  return reference.organization.filter(({ id }) => childIds.has(id))
    .map(({ id, name, acceptsChildren }) => ({ id, name, acceptsChildren }))
}

export function readScopedFixtureScope(scopeId: string, date: string): ScopeEntry | undefined {
  const scope = reference.organization.find(({ id, effectiveFrom }) => id === scopeId && (!effectiveFrom || effectiveFrom <= date))
  if (scope) return { id: scope.id, name: scope.name, acceptsChildren: scope.acceptsChildren }
}

function observation(row: ReferenceRow, id: MetricId): KpiResult {
  const value = row.values[id]
  if (value === undefined) throw new Error(`Missing reference observation for ${id} on ${row.date}`)
  return isMissingKpiStatus(value) ? { status: value, value: null } : { status: 'available', value }
}

function evaluate(definition: Definition, history: readonly { date: string; current: KpiResult }[],
  excludeReferenceHoliday: boolean, warn = definition.warn): KpiEvaluation {
  const { target, crit } = definition
  const direction = definition.direction === -1 ? -1 : 1
  if (definition.rule === 'info') return { kind: 'informational', direction, status: null }

  const last = history.at(-1)!
  const value = last.current.value === null ? null : Number(last.current.value)
  if (target !== null && warn !== null && crit !== null) {
    const status = value === null ? null : direction * (value - crit) <= 0 ? 'critical'
      : direction * (value - warn) <= 0 ? 'warning' : 'normal'
    return { kind: 'threshold', direction, target, warning: warn, critical: crit, status }
  }

  const limit = Number(definition.rule.slice('dow_baseline:'.length))
  const earlier = [1, 2, 3, 4].flatMap((week) => {
    const row = history[history.length - 1 - week * 7]
    return !row || holidays.has(row.date) || row.current.value === null ? [] : [Number(row.current.value)]
  }).sort((a, b) => a - b)
  const middle = Math.floor(earlier.length / 2)
  const baseline = earlier.length === 0 ? null : earlier.length % 2 === 1 ? earlier[middle]
    : (earlier[middle - 1] + earlier[middle]) / 2
  const status = value === null || baseline === null || baseline === 0 ||
    (excludeReferenceHoliday && holidays.has(last.date)) ? null
    : 100 * direction * (baseline - value) / Math.abs(baseline) > limit ? 'warning' : 'normal'
  return { kind: 'weekday-baseline', direction, baseline, adverseDeviationLimit: limit, status }
}

export function readScopedDashboardFixture(scopeId: string, snapshot: AnalyticalSnapshot, links: readonly ScopeLink[],
  beforeArrivalSnapshotId: string): ScopedDashboardData {
  const children = authorizedChildren(links, scopeId)
  const scope = reference.organization.find(({ id }) => id === scopeId)
  const firstActiveDate = scope?.effectiveFrom
  const applicable = metricIds.filter((id) => reference.definitions[id].scopeId === scopeId)
  if (applicable.length === 0 || (firstActiveDate && firstActiveDate > snapshot.referenceDate)) {
    return { children, historyStart: null, metrics: [], groups: [], correctedMetricIds: [] }
  }

  const overrides = new Map(historyOverrides[snapshot.snapshotId]?.map((row) => [row.date, row]))
  const history: ReferenceRow[] = reference.history.filter(({ date }) =>
    date <= snapshot.referenceDate && (!firstActiveDate || date >= firstActiveDate))
    .map((row) => overrides.get(row.date) ?? row)
  const preArrival = historyOverrides[beforeArrivalSnapshotId]?.find(({ date }) => date === snapshot.referenceDate)
  const correctedMetricIds = preArrival && snapshot.dataCutoff > snapshot.referenceDate
    ? applicable.filter((id) => preArrival.values[id] !== history.at(-1)?.values[id]) : []

  const { warningRevision } = reference
  const populationChange = scope?.acceptsChildren && scopeId !== 'U_SUP' ? marketplaceStart : undefined
  const metrics = applicable.map((id): ScopedMetric => {
    const definition = reference.definitions[id]
    const observations = history.map((row) => ({ date: row.date, current: observation(row, id) }))
    const warning = id === warningRevision.metricId && snapshot.revisionMorning !== null &&
      snapshot.revisionMorning >= warningRevision.effectiveMorning
      ? warningRevision.warning : definition.warn
    return {
      id, label: definition.name, name: definition.name,
      unit: definition.unit === '%' ? 'درصد' : definition.unit,
      window: definition.window as ScopedMetric['window'],
      reference: observations.at(-1)!.current,
      evaluation: evaluate(definition, observations, scope?.acceptsChildren === false, warning),
      series: dashboardRanges.map(({ value }) => dashboardTrendSeries(observations, value, populationChange)),
    }
  })
  const groups = groupsByScope[scopeId] ?? [{ label: 'شاخص‌های تیم', metricIds: applicable }]
  return { children, historyStart: history[0].date, metrics, groups, correctedMetricIds }
}
