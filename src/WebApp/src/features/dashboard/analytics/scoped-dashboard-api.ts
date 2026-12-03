import type { AnalyticalSnapshot } from './dashboard-analytics-model'
import { isBusinessDate, isKpiResult, isScopeEntries, isScopeEntry, isSnapshotContext, isSnapshotSelection, isTrendMetrics, record, sameSnapshot, text } from './dashboard-api-validation.ts'
import { dashboardMockPath } from './dashboard-mock-contract.ts'
import type { ScopedDashboardData, ScopedDashboardResult, ScopedDashboardRootResult, TeamWorkload } from './scoped-dashboard-model'

type ScopedRequestContext = {
  scopeId: string
  authorizationKey: string
  beforeArrival: boolean
}

export type ScopedDashboardRequest = ScopedRequestContext & { snapshot: AnalyticalSnapshot }
export type ScopedDashboardRootRequest = ScopedRequestContext & { date?: string }

export type ScopedDashboardRead = { request: ScopedDashboardRequest; attempt: number; result: ScopedDashboardResult }
export type ScopedDashboardReader = (signal: AbortSignal, request: ScopedDashboardRequest) => Promise<ScopedDashboardResult>

export function currentScopedResult<Request, Result>(request: Request | undefined, attempt: number,
  read: { request: Request; attempt: number; result: Result } | undefined) {
  return read && read.request === request && read.attempt === attempt ? read.result : undefined
}

function finite(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value)
}

function isEvaluation(value: unknown, hasObservation: boolean) {
  if (!record(value) || (value.direction !== 1 && value.direction !== -1) ||
    (value.status !== null && (!hasObservation || typeof value.status !== 'string' ||
      !['normal', 'warning', 'critical'].includes(value.status)))) return false

  switch (value.kind) {
    case 'threshold':
      return finite(value.target) && finite(value.warning) && finite(value.critical) &&
        value.direction * (value.target - value.warning) >= 0 && value.direction * (value.warning - value.critical) >= 0
    case 'weekday-baseline':
      return (finite(value.baseline) || value.baseline === null) &&
        (value.baseline !== null && value.baseline !== 0 || value.status === null) &&
        finite(value.adverseDeviationLimit) && value.adverseDeviationLimit > 0 && value.status !== 'critical'
    case 'informational':
      return value.status === null
    default:
      return false
  }
}

function isScopedData(data: unknown, scopeId: string, snapshot: AnalyticalSnapshot): data is ScopedDashboardData {
  if (!record(data) || Object.hasOwn(data, 'workload') ||
    !isScopeEntries(data.children) || data.children.some(({ id }) => id === scopeId) ||
    !Array.isArray(data.metrics) || !Array.isArray(data.groups) || !Array.isArray(data.correctedMetricIds)) return false

  const { metrics, groups, historyStart, correctedMetricIds } = data
  if (metrics.length === 0) return historyStart === null && groups.length === 0 && correctedMetricIds.length === 0
  if (!isBusinessDate(historyStart) || historyStart > snapshot.referenceDate) return false

  const summary: Record<string, unknown[]> = Object.create(null)
  for (const metric of metrics) {
    if (!record(metric) || !text(metric.id) || !isKpiResult(metric.reference) ||
      typeof metric.window !== 'string' || !['day', 'history', 'rolling7', 'rolling30', 'month-to-date'].includes(metric.window) ||
      !isEvaluation(metric.evaluation, metric.reference.status === 'available')) return false
    summary[metric.id] = [metric.reference, metric.unit]
  }
  if (!isTrendMetrics(metrics, summary, historyStart, snapshot.referenceDate)) return false

  const grouped = new Set<string>()
  for (const group of groups) {
    if (!record(group) || !text(group.label) || !Array.isArray(group.metricIds) || group.metricIds.length === 0) return false
    for (const id of group.metricIds) {
      if (!text(id) || !Object.hasOwn(summary, id) || grouped.has(id)) return false
      grouped.add(id)
    }
  }
  return grouped.size === metrics.length && new Set(correctedMetricIds).size === correctedMetricIds.length &&
    (correctedMetricIds.length === 0 || snapshot.dataCutoff > snapshot.referenceDate) &&
    correctedMetricIds.every((id) => text(id) && grouped.has(id))
}

function isTeamWorkload(value: unknown): value is TeamWorkload {
  if (!record(value)) return false
  if (value.kind === 'unavailable') return Object.keys(value).length === 1
  if (value.kind !== 'available' || Object.keys(value).length !== 2 || !Array.isArray(value.rows)) return false

  let previous = ''
  for (const row of value.rows) {
    if (!record(row) || Object.keys(row).length !== 2 || !text(row.member_id) ||
      row.member_id.trim() !== row.member_id || row.member_id <= previous ||
      typeof row.open_tasks !== 'number' || !Number.isSafeInteger(row.open_tasks) || row.open_tasks < 0) return false
    previous = row.member_id
  }
  return true
}

type ScopedResponse =
  | { kind: 'available'; body: Record<string, unknown>; snapshot: AnalyticalSnapshot; data: ScopedDashboardData }
  | Exclude<ScopedDashboardResult, { kind: 'available' }>

async function readScopedResponse(signal: AbortSignal, query: URLSearchParams,
  { scopeId, authorizationKey, beforeArrival }: ScopedRequestContext): Promise<ScopedResponse> {
  if (beforeArrival) query.set('lateArrival', 'before')
  const path = query.size > 0 ? dashboardMockPath + '?' + query : dashboardMockPath

  try {
    signal.throwIfAborted()
    const response = await fetch(path, {
      headers: { Accept: 'application/json' },
      cache: 'no-store', credentials: 'same-origin', redirect: 'error',
      signal: AbortSignal.any([signal, AbortSignal.timeout(10_000)]),
    })
    signal.throwIfAborted()
    if (response.status === 401) return { kind: 'unauthenticated' }
    if (response.status === 403) return { kind: 'forbidden' }
    if (response.status === 404) return { kind: 'inactive' }
    if (response.status === 409) return { kind: 'conflict' }
    if (response.status === 503) return { kind: 'unavailable' }
    if (!response.ok) return { kind: 'error' }

    const body: unknown = await response.json()
    signal.throwIfAborted()
    if (!record(body) || body.source !== 'development-mock' || !text(body.authorizationKey)) return { kind: 'error' }
    if (body.authorizationKey !== authorizationKey) return { kind: 'forbidden' }
    const { snapshot, data } = body
    if (body.scopeId !== scopeId || body.beforeArrival !== beforeArrival || !isSnapshotContext(snapshot) ||
      !isScopedData(data, scopeId, snapshot)) return { kind: 'error' }

    return { kind: 'available', body, snapshot, data }
  } catch {
    signal.throwIfAborted()
    return { kind: 'error' }
  }
}

export async function fetchScopedDashboard(signal: AbortSignal, request: ScopedDashboardRequest): Promise<ScopedDashboardResult> {
  const { scopeId, snapshot } = request
  const query = new URLSearchParams({ scope: scopeId, date: snapshot.referenceDate, snapshot: snapshot.snapshotId })
  const result = await readScopedResponse(signal, query, request)
  signal.throwIfAborted()
  if (result.kind !== 'available') return result
  if (!sameSnapshot(snapshot, result.snapshot) || Object.hasOwn(result.body, 'workload')) return { kind: 'error' }
  return { kind: 'available', data: result.data }
}

export async function fetchScopedDashboardRoot(signal: AbortSignal,
  request: ScopedDashboardRootRequest): Promise<ScopedDashboardRootResult> {
  const { date, scopeId, beforeArrival } = request
  const query = new URLSearchParams()
  if (date !== undefined) query.set('date', date)

  const result = await readScopedResponse(signal, query, request)
  signal.throwIfAborted()
  if (result.kind !== 'available') return { kind: result.kind === 'inactive' ? 'unavailable' : result.kind }

  const { snapshot, data, body: { scope, dates, correctionArrivalDate, workload } } = result
  if (!isScopeEntry(scope) || scope.id !== scopeId || !isSnapshotSelection(dates, snapshot, date, beforeArrival)) {
    return { kind: 'error' }
  }
  const { historyStart, correctedMetricIds } = data
  if (historyStart !== null && dates.some(({ referenceDate }) => referenceDate < historyStart)) return { kind: 'error' }
  if (correctionArrivalDate !== null && (!isBusinessDate(correctionArrivalDate) || correctedMetricIds.length === 0 ||
    correctionArrivalDate <= snapshot.referenceDate || correctionArrivalDate > snapshot.dataCutoff)) return { kind: 'error' }
  if (workload !== undefined && (scope.acceptsChildren !== false || !isTeamWorkload(workload))) {
    return { kind: 'error' }
  }

  return {
    kind: 'available', scope, snapshot, referenceDates: dates.map(({ referenceDate }) => referenceDate),
    correctionArrivalDate, data, ...(workload === undefined ? {} : { workload }),
  }
}
