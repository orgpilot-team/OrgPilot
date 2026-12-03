import type { AnalyticalSnapshot, ScopeEntry } from './scoped-dashboard-model'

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
