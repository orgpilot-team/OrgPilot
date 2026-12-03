import { daysBetween, isBusinessDate, isScopeEntries, isSnapshotContext, isSnapshotSelection, record, text } from '../dashboard-api-validation.ts'
import { isMissingKpiStatus } from './senior-dashboard-model.ts'
import type { AnalyticalSnapshot } from '../scoped-dashboard-model'
import type { HistoryRow, KpiResult, SeniorDashboardData, SeniorDashboardResult, TrendSeries } from './senior-dashboard-model'

// Temporary development API. Replace this transport when the Backend Dashboard contract is approved.
export const seniorDashboardMockPath = '/__didrah-dev/senior-dashboard'
export const seniorDashboardMockScopeId = 'ORG'

type SnapshotMetadata = AnalyticalSnapshot & Pick<SeniorDashboardData, 'correction'>

export type SeniorDashboardMockResponse = {
  source: 'development-mock'
  authorizationKey: string
  scopeId: string
  beforeArrival: boolean
  historyStart: string
  dates: readonly AnalyticalSnapshot[]
  snapshot: SnapshotMetadata
  sections: Omit<SeniorDashboardData, keyof SnapshotMetadata>
}

function numericValue(value: unknown): value is string {
  return typeof value === 'string' && /^-?\d+(\.\d+)?$/.test(value) && Number.isFinite(Number(value))
}

function optionalNumber(value: unknown) {
  return value === null || typeof value === 'number' && Number.isFinite(value)
}

export function isKpiResult(result: unknown): result is KpiResult {
  return record(result) && (result.status === 'available' ? numericValue(result.value) :
    isMissingKpiStatus(result.status) && result.value === null)
}

function sameResult(a: KpiResult, b: KpiResult) {
  return a.status === b.status && a.value === b.value
}

function isMockResponse(
  value: unknown, requestedDate: string | undefined, beforeArrival: boolean,
): value is SeniorDashboardMockResponse {
  if (!record(value) || value.source !== 'development-mock' || !text(value.authorizationKey) ||
    value.scopeId !== seniorDashboardMockScopeId || value.beforeArrival !== beforeArrival ||
    !isBusinessDate(value.historyStart) || !isSnapshotContext(value.snapshot) || !record(value.sections) ||
    !isSnapshotSelection(value.dates, value.snapshot, requestedDate, beforeArrival)) return false

  const { referenceDate, dataCutoff, correction } = value.snapshot
  const historyStart = value.historyStart
  if (value.dates.some((entry) => entry.referenceDate < historyStart)) return false

  const { financial, operational, trend, units } = value.sections
  if (!record(financial) || !record(operational) || !record(trend)) return false

  const summary = {
    K_ORG_NET_REV: [financial.revenue, financial.revenueUnit],
    K_ORG_REV_MTD_ATTAIN: [financial.attainment, financial.attainmentUnit],
    K_ORG_ORDERS: [financial.orders, financial.ordersUnit],
    K_ORG_ONTIME: [operational.delivery, operational.deliveryUnit],
    K_ORG_CSAT: [operational.csat, operational.csatUnit],
    K_ORG_FRT_MED: [operational.responseTime, operational.responseUnit],
  }
  const { threshold } = financial
  const { deliveryStatus } = operational
  return isSnapshotCorrection(correction, referenceDate, dataCutoff, summary) &&
    [financial.orderBaseline, financial.attainmentTarget, operational.deliveryTarget, operational.onTime,
      operational.delivered, operational.csatTarget, operational.responses, operational.responseTarget].every(optionalNumber) &&
    (threshold === null || isKpiResult(financial.attainment) && financial.attainment.status === 'available' &&
      record(threshold) && Number.isFinite(threshold.value) &&
      (threshold.status === 'critical' || threshold.status === 'warning') && typeof threshold.atThreshold === 'boolean') &&
    (deliveryStatus === null || isKpiResult(operational.delivery) && operational.delivery.status === 'available' &&
      (deliveryStatus === 'critical' || deliveryStatus === 'warning' || deliveryStatus === 'normal')) &&
    isTrendData(trend, summary, historyStart, referenceDate) &&
    isScopeEntries(units)
}

function isSnapshotCorrection(
  correction: unknown, referenceDate: string, dataCutoff: string, summary: Record<string, unknown[]>,
) {
  if (correction === null) return dataCutoff === referenceDate
  if (!record(correction) || !isBusinessDate(correction.arrivalDate) || correction.arrivalDate <= referenceDate ||
    correction.arrivalDate > dataCutoff || !text(correction.summary) || !Array.isArray(correction.metricIds) ||
    correction.metricIds.length === 0 || new Set(correction.metricIds).size !== correction.metricIds.length) return false

  return correction.metricIds.every((id: unknown) => {
    if (typeof id !== 'string' || !Object.hasOwn(summary, id)) return false
    const [value] = summary[id]
    return isKpiResult(value) && value.status === 'available'
  })
}

function isTrendData(
  trend: Record<string, unknown>, summary: Record<string, unknown[]>, historyStart: string, referenceDate: string,
) {
  const { ranges, metrics, defaultRange, evidenceScope, evidenceSource } = trend
  if (!text(evidenceScope) || !text(evidenceSource) || !Array.isArray(ranges) || !Array.isArray(metrics)) return false
  const rangeValues = [7, 14, 30, 0] as const
  if (ranges.length !== rangeValues.length || defaultRange !== 30 ||
    !ranges.every((range: unknown, index) => record(range) && range.value === rangeValues[index] && text(range.label))) return false
  return isTrendMetrics(metrics, summary, historyStart, referenceDate)
}

export function isTrendMetrics(metrics: unknown[], summary: Record<string, unknown[]>, historyStart: string, referenceDate: string) {
  const rangeValues = [7, 14, 30, 0] as const
  const allDays = daysBetween(historyStart, referenceDate) + 1
  if (allDays < 1 || metrics.length !== Object.keys(summary).length) return false
  const seen = new Set<string>()
  return metrics.every((metric: unknown) => {
    if (!record(metric) || !text(metric.id) || seen.has(metric.id) || !Object.hasOwn(summary, metric.id) || !text(metric.label) ||
      !text(metric.name) || !text(metric.unit) || !isKpiResult(metric.reference) || !Array.isArray(metric.series) ||
      metric.series.length !== rangeValues.length) return false
    seen.add(metric.id)

    const [value, unit] = summary[metric.id]
    if (!isKpiResult(value) || !sameResult(value, metric.reference) || unit !== metric.unit) return false

    const metricSeries: unknown[] = metric.series
    const history = metricSeries[3]
    if (!isTrendSeries(history, 0, allDays, referenceDate) || !sameResult(history.rows[allDays - 1].current, value)) return false

    return rangeValues.slice(0, -1).every((range, index) => {
      const series = metricSeries[index]
      if (!isTrendSeries(series, range, allDays, referenceDate)) return false
      const offset = allDays - series.rows.length
      return series.rows.every((row, i) => sameResult(row.current, history.rows[offset + i].current) &&
        (!series.hasPrevious || row.previous === history.rows[offset - range + i].current.value))
    })
  })
}

function isTrendSeries(value: unknown, range: number, allDays: number, referenceDate: string): value is TrendSeries {
  if (!record(value) || value.range !== range || typeof value.hasPrevious !== 'boolean' ||
    (value.coverageNotice !== null && !text(value.coverageNotice)) ||
    (value.hasPrevious ? value.comparisonNotice !== null : !text(value.comparisonNotice)) ||
    !Array.isArray(value.rows) || value.rows.length !== (range === 0 ? allDays : Math.min(range, allDays))) return false

  const { rows, hasPrevious } = value
  if (hasPrevious && (range === 0 || allDays < range * 2)) return false
  return rows.every((row: unknown, index): row is HistoryRow => {
    if (!record(row) || !isBusinessDate(row.date) || !isKpiResult(row.current) ||
      daysBetween(row.date, referenceDate) !== rows.length - 1 - index) return false
    return hasPrevious
      ? isBusinessDate(row.previousDate) && daysBetween(row.previousDate, row.date) === range &&
        row.current.status === 'available' && numericValue(row.previous)
      : row.previousDate === null && row.previous === null
  })
}

export async function fetchSeniorDashboardMock(
  signal: AbortSignal,
  authorizationKey: string,
  requestedDate: string | undefined,
  beforeArrival: boolean,
): Promise<SeniorDashboardResult> {
  try {
    const query = new URLSearchParams()
    if (requestedDate) query.set('date', requestedDate)
    if (beforeArrival) query.set('lateArrival', 'before')
    const path = query.size ? seniorDashboardMockPath + '?' + query.toString() : seniorDashboardMockPath
    const response = await fetch(path, {
      headers: { Accept: 'application/json' },
      cache: 'no-store',
      credentials: 'same-origin',
      redirect: 'error',
      signal: AbortSignal.any([signal, AbortSignal.timeout(10_000)]),
    })
    if (response.status === 401) return { kind: 'unauthenticated' }
    if (response.status === 403) return { kind: 'forbidden' }
    if (response.status === 404 || response.status === 503) return { kind: 'unavailable' }
    if (!response.ok) return { kind: 'error' }

    const body: unknown = await response.json()
    if (!isMockResponse(body, requestedDate, beforeArrival)) return { kind: 'error' }
    if (body.authorizationKey !== authorizationKey) return { kind: 'forbidden' }
    return {
      kind: 'available',
      data: { ...body.sections, ...body.snapshot },
      referenceDates: body.dates.map((entry) => entry.referenceDate),
      mocked: true,
    }
  } catch {
    return { kind: 'error' }
  }
}
