import type { DashboardCatalogEntry, DashboardCatalogResponse } from '../../shared/api/account-contract.ts'
import type { PublishedReport, ReportReadAccess } from '../../shared/api/published-report-api.ts'
import { productRequest, productUrl } from '../../shared/api/product-http.ts'

export type ReportCatalog = ReadonlyMap<string, DashboardCatalogEntry>

export function reportCatalogKey(scope: string, kpi: string) {
  return JSON.stringify([scope, kpi])
}

/** Optional presentation metadata only: never substitute another snapshot or
 * use current targets/labels for a historical publication. */
export async function readReportCatalog(access: ReportReadAccess, report: PublishedReport,
  signal: AbortSignal): Promise<ReportCatalog> {
  const { version, presentation: { content, charts } } = report.view
  const scopes = [...new Set([...content.numbers.map(row => row.entity_id), ...charts.map(chart => chart.scopeRef)])]
  const results = new Map<string, DashboardCatalogEntry>()
  const fence = version.snapshotId === access.dashboard.snapshotId
    ? { expectedSnapshotId: access.dashboard.snapshotId }
    : { expectedSnapshotId: access.dashboard.snapshotId, dataThrough: version.dataThrough,
      expectedHistoricalSnapshotId: version.snapshotId }
  // Bound the optional enrichment; the published report remains readable without it.
  await Promise.all(scopes.slice(0, 20).map(async scopeId => {
    try {
      const value = await productRequest<DashboardCatalogResponse>('GetDashboardCatalog',
        productUrl('dashboard/catalog', { ...fence, scopeId }), signal)
      if (value.scopeId !== scopeId || value.snapshot.id !== version.snapshotId ||
        value.snapshot.organizationVersion !== version.organizationVersion ||
        value.snapshot.policyVersion !== version.policyVersion || value.cutoff !== version.dataThrough ||
        value.items.length > 256 || new Set(value.items.map(item => item.kpiId)).size !== value.items.length) return
      for (const item of value.items) {
        if (item.kpiId.trim() && item.label.trim() && item.unit.trim()) {
          results.set(reportCatalogKey(scopeId, item.kpiId), item)
        }
      }
    } catch {
      // A missing or denied catalog does not invalidate authorized published content.
      signal.throwIfAborted()
    }
  }))
  signal.throwIfAborted()
  return results
}
