import type { SeniorDashboardData, SeniorDashboardResult } from './senior-dashboard-model'

// Temporary development API. Replace this transport when the Backend Dashboard contract is approved.
export const seniorDashboardMockPath = '/__didrah-dev/senior-dashboard'

export type SeniorDashboardMockResponse = { source: 'development-mock'; data: SeniorDashboardData }

function record(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

function text(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function date(value: unknown) {
  return text(value) && /^\d{4}-\d{2}-\d{2}$/.test(value) && Number.isFinite(Date.parse(value))
}

function numericText(value: unknown) {
  return text(value) && Number.isFinite(Number(value))
}

function isMockResponse(value: unknown): value is SeniorDashboardMockResponse {
  if (!record(value) || value.source !== 'development-mock' || !record(value.data)) return false
  const { referenceDate, dateNotice, financial, operational, trend, units } = value.data
  if (!date(referenceDate) || !text(dateNotice) || !record(financial) || !record(operational) || !record(trend)) return false

  const { threshold } = financial
  return [financial.revenue, financial.orders, financial.attainment, operational.delivery, operational.csat,
    operational.responseTime].every(numericText) &&
    [financial.orderBaseline, financial.attainmentTarget, operational.deliveryTarget, operational.onTime,
      operational.delivered, operational.csatTarget, operational.responses, operational.responseTarget].every(Number.isFinite) &&
    (threshold === null || record(threshold) && Number.isFinite(threshold.value) &&
      (threshold.status === 'critical' || threshold.status === 'warning') && typeof threshold.atThreshold === 'boolean') &&
    (operational.deliveryStatus === 'critical' || operational.deliveryStatus === 'warning' || operational.deliveryStatus === 'normal') &&
    isTrendData(trend) && Array.isArray(units) && units.every((unit: unknown) => record(unit) &&
      text(unit.id) && text(unit.name) && text(unit.description) &&
      (unit.icon === 'commercial' || unit.icon === 'operations' || unit.icon === 'support'))
}

function isTrendData(trend: Record<string, unknown>) {
  const { ranges, metrics, defaultRange, evidenceScope, evidenceSource } = trend
  if (!text(evidenceScope) || !text(evidenceSource) || !Array.isArray(ranges) || !Array.isArray(metrics)) return false
  if (!ranges.every((range: unknown) => record(range) && Number.isInteger(range.value) && text(range.label)) ||
    !ranges.some((range) => range.value === defaultRange) || metrics.length === 0) return false

  return metrics.every((metric: unknown) => record(metric) && text(metric.id) && text(metric.label) && text(metric.name) &&
    text(metric.unit) && numericText(metric.referenceValue) && Array.isArray(metric.series) &&
    metric.series.every((series: unknown) => record(series) && ranges.some((range) => range.value === series.range) &&
      typeof series.hasPrevious === 'boolean' && (series.comparisonNotice === null || text(series.comparisonNotice)) &&
      Array.isArray(series.rows) && series.rows.every((row: unknown) => record(row) && date(row.date) &&
        (row.previousDate === null || date(row.previousDate)) && (row.current === null || numericText(row.current)) &&
        (row.previous === null || numericText(row.previous)))))
}

export async function fetchSeniorDashboardMock(signal: AbortSignal): Promise<SeniorDashboardResult> {
  try {
    const response = await fetch(seniorDashboardMockPath, {
      headers: { Accept: 'application/json' },
      cache: 'no-store',
      credentials: 'same-origin',
      redirect: 'error',
      signal: AbortSignal.any([signal, AbortSignal.timeout(10_000)]),
    })
    if (response.status === 401 || response.status === 403) return { kind: 'forbidden' }
    if (response.status === 404 || response.status === 503) return { kind: 'unavailable' }
    if (!response.ok) return { kind: 'error' }

    const body: unknown = await response.json()
    return isMockResponse(body) ? { kind: 'available', data: body.data, mocked: true } : { kind: 'error' }
  } catch {
    return { kind: 'error' }
  }
}
