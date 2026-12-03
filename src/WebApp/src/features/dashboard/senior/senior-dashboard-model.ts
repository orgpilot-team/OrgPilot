import type { AnalyticalSnapshot, ScopeEntry } from '../scoped-dashboard-model'

const missingKpiLabels = {
  'missing-source': 'داده دریافت نشده',
  'not-computable': 'قابل محاسبه نیست',
  unavailable: 'نتیجه در دسترس نیست',
}

export type MissingKpiStatus = keyof typeof missingKpiLabels

export type KpiResult =
  | { status: 'available'; value: string }
  | { status: MissingKpiStatus; value: null }

export function isMissingKpiStatus(status: unknown): status is MissingKpiStatus {
  return typeof status === 'string' && Object.hasOwn(missingKpiLabels, status)
}

export function missingKpiLabel(status: MissingKpiStatus) {
  return missingKpiLabels[status]
}

export type FinancialPerformanceData = {
  revenue: KpiResult
  revenueUnit: string
  orders: KpiResult
  ordersUnit: string
  orderBaseline: number | null
  attainment: KpiResult
  attainmentUnit: string
  attainmentTarget: number | null
  threshold: { value: number; status: 'critical' | 'warning'; atThreshold: boolean } | null
}

export type OperationalPerformanceData = {
  delivery: KpiResult
  deliveryUnit: string
  deliveryTarget: number | null
  deliveryStatus: 'critical' | 'warning' | 'normal' | null
  onTime: number | null
  delivered: number | null
  csat: KpiResult
  csatUnit: string
  csatTarget: number | null
  responses: number | null
  responseTime: KpiResult
  responseUnit: string
  responseTarget: number | null
}

export type HistoryRow = {
  date: string
  previousDate: string | null
  current: KpiResult
  previous: string | null
}

export type TrendSeries = {
  range: number
  rows: readonly HistoryRow[]
  hasPrevious: boolean
  coverageNotice: string | null
  comparisonNotice: string | null
}

export type TrendMetric = {
  id: string
  label: string
  name: string
  unit: string
  reference: KpiResult
  series: readonly TrendSeries[]
}

export type TrendData = {
  metrics: readonly TrendMetric[]
  ranges: { value: number; label: string }[]
  defaultRange: number
  evidenceScope: string
  evidenceSource: string
}

export type SeniorDashboardData = AnalyticalSnapshot & {
  correction: { arrivalDate: string; summary: string; metricIds: readonly string[] } | null
  financial: FinancialPerformanceData
  operational: OperationalPerformanceData
  trend: TrendData
  units: readonly ScopeEntry[]
}

export type SeniorDashboardResult =
  | { kind: 'available'; data: SeniorDashboardData; referenceDates: readonly string[]; mocked: boolean }
  | { kind: 'loading' | 'unavailable' | 'unauthenticated' | 'forbidden' | 'error' }

const persianDateOptions = { calendar: 'persian', numberingSystem: 'arabext', timeZone: 'UTC' } as const
const persianDate = new Intl.DateTimeFormat('fa-IR', { ...persianDateOptions, dateStyle: 'long' })
const chartDate = new Intl.DateTimeFormat('fa-IR', { ...persianDateOptions, day: 'numeric', month: 'long' })
const digits = '۰۱۲۳۴۵۶۷۸۹'

export function amount(value: string | number) {
  return String(value).replace(/[0-9.]/g, (char) => char === '.' ? '٫' : digits[Number(char)])
}

export function fullDate(date: string) {
  return persianDate.format(new Date(`${date}T12:00:00Z`))
}

export function shortDate(date: string) {
  return chartDate.format(new Date(`${date}T12:00:00Z`))
}
