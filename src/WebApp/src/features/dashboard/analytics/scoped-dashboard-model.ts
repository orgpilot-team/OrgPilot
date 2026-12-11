import type { AnalyticalSnapshot, ScopeEntry, TrendMetric } from './dashboard-analytics-model'
import type { AdditionalKpiItem } from '../../../shared/api/account-contract'

type EvaluationStatus = 'normal' | 'warning' | 'critical' | null

export type KpiEvaluation = {
  direction: 1 | -1
  status: EvaluationStatus
} & (
  | { kind: 'threshold'; target: number; warning: number; critical: number }
  | { kind: 'weekday-baseline'; baseline: number | null; adverseDeviationLimit: number }
  | { kind: 'informational' }
)

export type ScopedMetric = TrendMetric & {
  window: 'day' | 'history' | 'rolling7' | 'rolling30' | 'month-to-date'
  evaluation: KpiEvaluation
  support?: { numerator: number | null; population: number | null }
}

export type KpiGroup = { label: string; metricIds: readonly string[] }

export type TeamWorkloadRow = Readonly<{ member_id: string; open_tasks: number }>

export type TeamWorkload =
  | { kind: 'available'; rows: readonly TeamWorkloadRow[] }
  | { kind: 'unavailable' }

export type AdditionalDashboardData =
  | { kind: 'available'; items: readonly AdditionalKpiItem[]; from: string; through: string }
  | { kind: 'unavailable' }

export type ScopedDashboardData = {
  additional?: AdditionalDashboardData
  children: readonly ScopeEntry[]
  historyStart: string | null
  metrics: readonly ScopedMetric[]
  groups: readonly KpiGroup[]
  correctedMetricIds: readonly string[]
}

type ScopedReadFailure = 'unavailable' | 'inactive' | 'unauthenticated' | 'forbidden' | 'conflict' | 'error'

export type ScopedDashboardResult =
  | { kind: 'available'; data: ScopedDashboardData }
  | { kind: ScopedReadFailure }

export type ScopedDashboardRootResult =
  | {
    kind: 'available'
    scope: ScopeEntry
    snapshot: AnalyticalSnapshot
    referenceDates: readonly string[]
    correctionArrivalDate: string | null
    data: ScopedDashboardData
    workload?: TeamWorkload
    mocked?: boolean
    salesTarget?: import('../../../shared/api/account-contract').DashboardSalesTarget
  }
  | { kind: Exclude<ScopedReadFailure, 'inactive'> }

export const dashboardRanges = [
  { value: 7, label: '۷ روز گذشته' },
  { value: 14, label: '۱۴ روز گذشته' },
  { value: 30, label: '۳۰ روز گذشته' },
  { value: 0, label: 'همهٔ تاریخچه' },
]
