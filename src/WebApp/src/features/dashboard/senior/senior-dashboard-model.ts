export type FinancialPerformanceData = {
  revenue: string
  orders: string
  orderBaseline: number
  attainment: string
  attainmentTarget: number
  threshold: { value: number; status: 'critical' | 'warning'; atThreshold: boolean } | null
}

export type OperationalPerformanceData = {
  delivery: string
  deliveryTarget: number
  deliveryStatus: 'critical' | 'warning' | 'normal'
  onTime: number
  delivered: number
  csat: string
  csatTarget: number
  responses: number
  responseTime: string
  responseTarget: number
}

export type HistoryRow = {
  date: string
  previousDate: string | null
  current: string | null
  previous: string | null
}

export type TrendSeries = {
  range: number
  rows: readonly HistoryRow[]
  hasPrevious: boolean
  comparisonNotice: string | null
}

export type TrendMetric = {
  id: string
  label: string
  name: string
  unit: string
  referenceValue: string
  series: readonly TrendSeries[]
}

export type TrendData = {
  metrics: readonly TrendMetric[]
  ranges: { value: number; label: string }[]
  defaultRange: number
  evidenceScope: string
  evidenceSource: string
}

export type ExplorerUnit = {
  id: string
  name: string
  description: string
  icon: 'commercial' | 'operations' | 'support'
}

export type SeniorDashboardData = {
  referenceDate: string
  dateNotice: string
  financial: FinancialPerformanceData
  operational: OperationalPerformanceData
  trend: TrendData
  units: readonly ExplorerUnit[]
}

export type SeniorDashboardResult =
  | { kind: 'available'; data: SeniorDashboardData; mocked: boolean }
  | { kind: 'loading' | 'unavailable' | 'forbidden' | 'error' }

const gregorian = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'gregory', timeZone: 'UTC', day: 'numeric', month: 'long', year: 'numeric',
})
const chartDate = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'persian', timeZone: 'UTC', day: 'numeric', month: 'long',
})
const digits = '۰۱۲۳۴۵۶۷۸۹'

export function amount(value: string | number) {
  return String(value).replace(/[0-9.]/g, (char) => char === '.' ? '٫' : digits[Number(char)])
}

export function fullDate(date: string) {
  return gregorian.format(new Date(`${date}T12:00:00Z`))
}

export function shortDate(date: string) {
  return chartDate.format(new Date(`${date}T12:00:00Z`))
}
