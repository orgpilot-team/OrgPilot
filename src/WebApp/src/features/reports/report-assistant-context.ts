import type { ScopedPublishedReportVersion } from '../../shared/api/account-contract.ts'

export const maxReportSelectedText = 1200

/** In-memory shell handoff, not a navigation URL or a grant. */
export function reportAssistantParams(version: ScopedPublishedReportVersion, selectedText?: string) {
  const params = new URLSearchParams({
    reportVersion: version.versionRef, scope: version.scopeId, snapshot: version.snapshotId,
  })
  const selection = selectedText?.trim()
  if (selection && selection.length <= maxReportSelectedText) params.set('reportSelection', selection)
  return params
}
