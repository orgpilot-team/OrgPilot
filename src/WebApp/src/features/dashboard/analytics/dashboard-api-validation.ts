import { missingKpiStatuses } from './dashboard-analytics-model.ts'
import type { AnalyticalSnapshot, HistoryRow, KpiResult, MissingKpiStatus, ScopeEntry, TrendSeries } from './dashboard-analytics-model'

export function record(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

export function text(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

export function isScopeEntry(entry: unknown): entry is ScopeEntry {
  return record(entry) && text(entry.id) && text(entry.name) &&
    (entry.description === undefined || text(entry.description)) &&
    (entry.icon === undefined || entry.icon === 'commercial' || entry.icon === 'operations' || entry.icon === 'support') &&
    (entry.acceptsChildren === undefined || typeof entry.acceptsChildren === 'boolean')
}

export function isScopeEntries(value: unknown): value is ScopeEntry[] {
  return Array.isArray(value) && value.every(isScopeEntry) && new Set(value.map(({ id }) => id)).size === value.length
}

export function isBusinessDate(value: unknown): value is string {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) &&
    Number.isFinite(Date.parse(value)) && new Date(value).toISOString().slice(0, 10) === value
}

export function daysBetween(first: string, last: string) {
  return (Date.parse(last) - Date.parse(first)) / 86_400_000
}

export function isSnapshotContext(value: unknown): value is AnalyticalSnapshot & Record<string, unknown> {
  return record(value) && isBusinessDate(value.referenceDate) && isBusinessDate(value.dataCutoff) &&
    value.dataCutoff >= value.referenceDate && isBusinessDate(value.revisionMorning) &&
    daysBetween(value.dataCutoff, value.revisionMorning) === 1 && text(value.snapshotId)
}

export function sameSnapshot(first: AnalyticalSnapshot, second: AnalyticalSnapshot) {
  return first.referenceDate === second.referenceDate && first.snapshotId === second.snapshotId &&
    first.dataCutoff === second.dataCutoff && first.revisionMorning === second.revisionMorning
}

export function isSnapshotSelection(dates: unknown, selected: AnalyticalSnapshot, requestedDate: string | undefined,
  beforeArrival: boolean): dates is AnalyticalSnapshot[] {
  return Array.isArray(dates) && dates.length > 0 && dates.every(isSnapshotContext) &&
    dates.every((entry, index) => entry.dataCutoff <= dates[0].referenceDate &&
      (!beforeArrival || entry.referenceDate === entry.dataCutoff) &&
      (index === 0 || dates[index - 1].referenceDate > entry.referenceDate)) &&
    new Set(dates.map(({ snapshotId }) => snapshotId)).size === dates.length &&
    selected.referenceDate === (requestedDate ?? dates[0].referenceDate) &&
    dates.some((entry) => sameSnapshot(entry, selected))
}

export function isMissingKpiStatus(status: unknown): status is MissingKpiStatus {
  return missingKpiStatuses.some((missingStatus) => missingStatus === status)
}

function numericValue(value: unknown): value is string {
  return typeof value === 'string' && /^-?\d+(\.\d+)?$/.test(value) && Number.isFinite(Number(value))
}

export function isKpiResult(result: unknown): result is KpiResult {
  return record(result) && (result.status === 'available' ? numericValue(result.value) :
    isMissingKpiStatus(result.status) && result.value === null)
}

function sameResult(a: KpiResult, b: KpiResult) {
  return a.status === b.status && a.value === b.value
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
