import type { KpiResult, TrendMetric } from './senior/senior-dashboard-model'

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
  revisionMorning: string
  snapshotId: string
}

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
}

export type KpiGroup = { label: string; metricIds: readonly string[] }

export type TeamWorkloadRow = Readonly<{ member_id: string; open_tasks: number }>

export type TeamWorkload =
  | { kind: 'available'; rows: readonly TeamWorkloadRow[] }
  | { kind: 'unavailable' }

export type ScopedDashboardData = {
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
  }
  | { kind: Exclude<ScopedReadFailure, 'inactive'> }

export const dashboardRanges = [
  { value: 7, label: '۷ روز گذشته' },
  { value: 14, label: '۱۴ روز گذشته' },
  { value: 30, label: '۳۰ روز گذشته' },
  { value: 0, label: 'همهٔ تاریخچه' },
]

export function dashboardTrendSeries(history: readonly { date: string; current: KpiResult }[], range: number,
  populationChange?: string) {
  const end = history.length
  const current = range === 0 ? history : history.slice(-range)
  const previous = range > 0 && end >= range * 2 ? history.slice(end - range * 2, end - range) : []
  const missingCurrent = current.some((row) => row.current.value === null)
  let coverageNotice: string | null = null
  if (range > current.length) {
    coverageNotice = 'تاریخچهٔ موجود کوتاه‌تر از بازهٔ انتخاب‌شده است'
  } else if (missingCurrent) {
    coverageNotice = 'در بخشی از این بازه، مقدار عددی برای شاخص وجود ندارد'
  }

  let comparisonNotice: string | null = null
  if (previous.length !== current.length) {
    comparisonNotice = 'تاریخچهٔ کافی برای مقایسه با دورهٔ قبل وجود ندارد'
  } else if (populationChange && previous[0].date < populationChange && current.at(-1)!.date >= populationChange) {
    comparisonNotice = 'پوشش مارکت‌پلیس در این دو دوره یکسان نیست'
  } else if (missingCurrent || previous.some((row) => row.current.value === null)) {
    comparisonNotice = 'دادهٔ کافی برای مقایسهٔ معتبر این دو دوره وجود ندارد'
  }

  const hasPrevious = comparisonNotice === null
  const rows = current.map((row, index) => ({
    date: row.date,
    current: { ...row.current },
    previousDate: hasPrevious ? previous[index].date : null,
    previous: hasPrevious ? previous[index].current.value : null,
  }))
  return { range, rows, hasPrevious, coverageNotice, comparisonNotice }
}
