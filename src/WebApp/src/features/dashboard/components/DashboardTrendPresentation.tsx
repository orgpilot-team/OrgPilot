import { useLayoutEffect, useMemo, useState } from 'react'
import type { ChartSpec, DashboardChartPresentation } from '../../../shared/api/account-contract'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { usePresentationContext, usePresentationReadScope } from '../../../shared/session/PresentationContext'
import { ProductCharts } from '../../../shared/visualization/charts/ProductCharts'
import type { ProductChartPresentation } from '../../../shared/visualization/charts/ProductCharts'
import { fetchBackendDashboardTrendChart } from '../analytics/dashboard-backend-api'
import type { DashboardTrendChartRequest, DashboardTrendChartResult } from '../analytics/dashboard-backend-api'
import type { AnalyticalSnapshot, HistoryRow, TrendMetric } from '../analytics/dashboard-analytics-model'
import { shortDate } from '../analytics/dashboard-format'

type AccessLost = (kind: 'unauthenticated' | 'forbidden') => void

export function useDashboardTrendChart(snapshot: AnalyticalSnapshot | undefined, metric: TrendMetric | undefined,
  rows: readonly HistoryRow[], range: number | undefined, compare: boolean, isReading: boolean, onAccessLost?: AccessLost) {
  const { readSuspended, accountSession, dashboardAccessKey } = usePresentationContext()
  const readScope = usePresentationReadScope()
  const currentSnapshotId = accountSession?.dashboard?.snapshotId
  const request = useMemo<DashboardTrendChartRequest | undefined>(() => {
    const evidence = metric?.evidence
    const pin = snapshot?.evidenceSnapshot
    if (!metric || !evidence || !snapshot || !pin || evidence.snapshotId !== pin.id || !currentSnapshotId ||
      range === undefined || ![7, 14, 30].includes(range) || rows.length !== range ||
      rows.some(row => row.current.status !== 'available')) return undefined
    return { snapshot: pin, scopeId: evidence.scopeId, cutoff: snapshot.dataCutoff, currentSnapshotId,
      measure: metric.id, unit: evidence.unit ?? metric.unit, definitionId: evidence.definitionId,
      sourceQueryId: evidence.sourceQueryId, rows, compare }
  }, [snapshot, metric, rows, range, compare, currentSnapshotId])
  const [read, setRead] = useState<{
    request: DashboardTrendChartRequest; authorizationKey: string; revision: number; cacheRevision: number
    result: DashboardTrendChartResult
  }>()
  const selected = Boolean(request && dashboardAccessKey && readScope)
  const settled = read && read.request === request && read.authorizationKey === dashboardAccessKey &&
    read.revision === readScope?.revision && read.cacheRevision === readScope.cacheRevision ? read.result : undefined
  const canRead = selected && !readSuspended && !isReading

  useLayoutEffect(() => {
    if (!canRead) {
      setRead(undefined)
      return
    }
    if (!request || !dashboardAccessKey || !readScope || settled) return
    const abort = new AbortController()
    const { revision, cacheRevision } = readScope
    const finish = (result: DashboardTrendChartResult) => {
      if (abort.signal.aborted || revision !== readScope.revision || cacheRevision !== readScope.cacheRevision) return
      if (result.kind === 'unauthenticated' || result.kind === 'forbidden') onAccessLost?.(result.kind)
      setRead({ request, authorizationKey: dashboardAccessKey, revision, cacheRevision, result })
    }
    void fetchBackendDashboardTrendChart(abort.signal, request).then(finish, () => finish({ kind: 'unavailable' }))
    return () => abort.abort()
  }, [canRead, request, dashboardAccessKey, readScope, settled, onAccessLost])

  return { selected, result: canRead ? settled : undefined, readSuspended }
}

export function DashboardChart({ chart, metadata, rows, showEvidence }: {
  chart: ChartSpec
  metadata?: DashboardChartPresentation | null
  rows?: readonly HistoryRow[]
  showEvidence?: boolean
}) {
  const options = useMemo<ProductChartPresentation | undefined>(() => {
    const previousDates = new Map(rows?.map(row => [row.previousEvidence?.pointId, row.previousDate]))
    const format: Pick<ProductChartPresentation, 'formatCategory' | 'formatPointDate' | 'categoryAxis' | 'revealDirection' | 'references' | 'showTitle' | 'showEvidence'> = {
      formatCategory: ({ id }) => shortDate(id),
      formatPointDate: (point, series) => {
        const date = series.id === 'previous' ? previousDates.get(point.lineage.evidenceRef) : point.categoryId
        return date ? shortDate(date) : null
      },
      categoryAxis: 'right-to-left',
      revealDirection: 'right-to-left',
      references: metadata?.references,
      showTitle: false,
      showEvidence,
    }
    if (chart.type === 'bar' || chart.type === 'grouped_bar') return { ...format, kind: 'luminous-column' }
    if (chart.type === 'line') return { ...format, kind: 'luminous-line',
      fill: metadata?.fill ?? 'none', interpolation: metadata?.interpolation ?? 'linear' }
    return undefined
  }, [chart, metadata, rows, showEvidence])
  return <ProductCharts charts={[chart]} unavailable={[]} presentation={options} />
}

export function DashboardTrendPresentation({ result, showEvidence }: {
  result: DashboardTrendChartResult | undefined
  showEvidence?: boolean
}) {
  if (result?.kind === 'available') {
    return <div className="dashboard-kpi-trend">
      <DashboardChart chart={result.chart} metadata={result.presentation} rows={result.rows} showEvidence={showEvidence} />
    </div>
  }
  if (result?.kind === 'conflict') return <PanelState kind="warning" title="نسخهٔ شواهد تغییر کرده است" />
  return result ? <PanelState kind="empty" title="نمودار این بازه در دسترس نیست" />
    : <PanelState kind="loading" title="در حال دریافت نمودار" />
}
