import type { EvidenceSnapshot } from '../../../shared/api/account-contract'

export type ScopeEntry = {
  id: string
  name: string
  description?: string
  icon?: 'commercial' | 'operations' | 'support'
  acceptsChildren?: boolean
}

export type AnalyticalSnapshot = {
  referenceDate: string
  dataCutoff: string
  revisionMorning: string | null
  restatementReason?: string | null
  snapshotId: string
  evidenceSnapshot?: EvidenceSnapshot
}

export const missingKpiStatuses = ['missing-source', 'not-computable', 'unavailable'] as const

export type MissingKpiStatus = typeof missingKpiStatuses[number]

export type KpiResult =
  | { status: 'available'; value: string }
  | { status: MissingKpiStatus; value: null }

export type DashboardPointEvidence = Readonly<{ pointId: string; readQueryId: string }>
export type DashboardMetricEvidence = Readonly<{
  snapshotId: string
  scopeId: string
  definitionId: string
  sourceQueryId: string
  unit?: string
}>

export type HistoryRow = {
  date: string
  previousDate: string | null
  current: KpiResult
  previous: string | null
  evidence?: DashboardPointEvidence
  previousEvidence?: DashboardPointEvidence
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
  evidence?: DashboardMetricEvidence
}
