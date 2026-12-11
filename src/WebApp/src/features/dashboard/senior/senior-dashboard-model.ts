import type { AnalyticalSnapshot, KpiResult, ScopeEntry, TrendMetric } from '../analytics/dashboard-analytics-model'
import type { AdditionalDashboardData } from '../analytics/scoped-dashboard-model'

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

export type TrendData = {
  metrics: readonly TrendMetric[]
  ranges: { value: number; label: string }[]
  defaultRange: number
  evidenceScope: string
  evidenceSource: string
}

export type SeniorDashboardData = AnalyticalSnapshot & {
  additional?: AdditionalDashboardData
  correction: { arrivalDate: string; summary: string; metricIds: readonly string[] } | null
  financial: FinancialPerformanceData
  operational: OperationalPerformanceData
  trend: TrendData
  units: readonly ScopeEntry[]
}

export type SeniorDashboardResult =
  | { kind: 'available'; data: SeniorDashboardData; referenceDates: readonly string[]; mocked: boolean }
  | { kind: 'loading' | 'unavailable' | 'unauthenticated' | 'forbidden' | 'error' }
