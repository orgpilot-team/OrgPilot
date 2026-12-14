import type { ScopedPublishedReportVersion } from '../../shared/api/account-contract.ts'

export function reportDates(versions: readonly ScopedPublishedReportVersion[]) {
  const dates = new Map<string, ScopedPublishedReportVersion[]>()
  for (const version of versions) {
    // A morning report covers data through the preceding business date. Preserve the API's version ordering.
    const morning = new Date(`${version.dataThrough}T00:00:00Z`)
    morning.setUTCDate(morning.getUTCDate() + 1)
    const key = morning.toISOString().slice(0, 10)
    const dateVersions = dates.get(key)
    if (dateVersions) dateVersions.push(version)
    else dates.set(key, [version])
  }
  return dates
}
