import { ExportOutlined, FileSearchOutlined, InfoCircleOutlined } from '@ant-design/icons'
import { Button, Modal, Radio, Select, Skeleton, Switch } from 'antd'
import { useReducedMotion } from 'motion/react'
import { useLayoutEffect, useMemo, useState, type ReactNode } from 'react'
import { useNavigate } from 'react-router'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { useDidrahTheme } from '../../../shared/design-system/theme/DidrahThemeProvider'
import { usePresentationContext, usePresentationReadScope } from '../../../shared/session/PresentationContext'
import { ProductCharts } from '../../../shared/visualization/charts/ProductCharts'
import { lineChartColors } from '../../../shared/visualization/charts/line-chart-option'
import { currentLabel, previousLabel } from '../components/KpiTrend'
import { TrendPlot } from '../components/TrendPlot'
import { fetchBackendSeniorTrendChart, seniorTrendPilot } from '../analytics/dashboard-backend-api'
import type { SeniorTrendChartRequest, SeniorTrendChartResult } from '../analytics/dashboard-backend-api'
import type { HistoryRow, TrendMetric } from '../analytics/dashboard-analytics-model'
import { amount, fullDate, missingKpiLabel, shortDate } from '../analytics/dashboard-format'
import type { SeniorDashboardData } from './senior-dashboard-model'

function EvidenceTable({ metric, rows, hasPrevious, snapshot, rangeLabel, queryId }: {
  metric: TrendMetric
  rows: readonly HistoryRow[]
  hasPrevious: boolean
  snapshot: SeniorDashboardData
  rangeLabel: string | undefined
  queryId?: string
}) {
  const { name, unit, reference } = metric
  const { referenceDate, dataCutoff, revisionMorning, snapshotId, correction, trend: { evidenceScope, evidenceSource } } = snapshot
  return (
    <div className="senior-dashboard-evidence">
      <dl>
        <div><dt>دامنه</dt><dd>{evidenceScope}</dd></div>
        <div><dt>تاریخ مرجع</dt><dd><time dateTime={referenceDate}>{fullDate(referenceDate)}</time></dd></div>
        <div>
          <dt>مقدار در تاریخ مرجع</dt>
          <dd>{reference.status === 'available'
            ? <><bdi dir="ltr">{amount(reference.value)}</bdi> {unit}</> : missingKpiLabel(reference.status)}</dd>
        </div>
        <div><dt>منبع</dt><dd>{evidenceSource}</dd></div>
        <div><dt>{revisionMorning ? 'داده‌های ورودی تا پایان روز' : 'پایان دورهٔ مشاهده'}</dt><dd><time dateTime={dataCutoff}>{fullDate(dataCutoff)}</time></dd></div>
        <div><dt>نسخهٔ داده‌ها</dt><dd><bdi dir="ltr">{snapshotId}</bdi></dd></div>
        {metric.evidence && <>
          <div><dt>شناسهٔ دامنه</dt><dd><bdi dir="ltr">{metric.evidence.scopeId}</bdi></dd></div>
          <div><dt>نسخهٔ تعریف شاخص</dt><dd><bdi dir="ltr">{metric.evidence.definitionId}</bdi></dd></div>
          <div><dt>کوئری مرجع</dt><dd><bdi dir="ltr">{metric.evidence.sourceQueryId}</bdi></dd></div>
        </>}
        {queryId && <div><dt>شناسهٔ خواندن شواهد</dt><dd><bdi dir="ltr">{queryId}</bdi></dd></div>}
        {revisionMorning && <div><dt>صبح متناظر با نسخه</dt><dd><time dateTime={revisionMorning}>{fullDate(revisionMorning)}</time></dd></div>}
        {snapshot.restatementReason && <div><dt>علت اصلاح نسخه</dt><dd>{snapshot.restatementReason}</dd></div>}
        {rangeLabel && <div><dt>بازهٔ تحلیل</dt><dd>{rangeLabel}</dd></div>}
        {correction && <div><dt>تاریخ دریافت داده‌های دیررس</dt><dd><time dateTime={correction.arrivalDate}>{fullDate(correction.arrivalDate)}</time></dd></div>}
      </dl>
      {correction && <p className="senior-dashboard-correction">{correction.summary}</p>}
      <div className="senior-dashboard-evidence-scroll didrah-scrollbar" tabIndex={0} role="region" aria-label="جدول روند شاخص">
        <table>
          <caption>{name} · {unit}</caption>
          <thead>
            <tr>
              <th scope="col">تاریخ</th>
              <th scope="col">{currentLabel}</th>
              {metric.evidence && <th scope="col">شناسهٔ شاهد</th>}
              {hasPrevious && <th scope="col">تاریخ دورهٔ قبل</th>}
              {hasPrevious && <th scope="col">{previousLabel}</th>}
              {hasPrevious && metric.evidence && <th scope="col">شاهد دورهٔ قبل</th>}
            </tr>
          </thead>
          <tbody>
            {[...rows].reverse().map((row) => (
              <tr key={row.date}>
                <th scope="row"><time dateTime={row.date}>{fullDate(row.date)}</time></th>
                <td>{row.current.status === 'available' ? <bdi dir="ltr">{amount(row.current.value)}</bdi>
                  : missingKpiLabel(row.current.status)}</td>
                {metric.evidence && <td><bdi dir="ltr">{row.evidence?.pointId ?? '—'}</bdi></td>}
                {hasPrevious && <td>{row.previousDate && fullDate(row.previousDate)}</td>}
                {hasPrevious && <td>{row.previous !== null && <bdi dir="ltr">{amount(row.previous)}</bdi>}</td>}
                {hasPrevious && metric.evidence && <td><bdi dir="ltr">{row.previousEvidence?.pointId ?? '—'}</bdi></td>}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

export function TrendAnalysis({ snapshot, loading, isReading, onAccessLost }: {
  snapshot: SeniorDashboardData | undefined
  loading: boolean
  isReading: boolean
  onAccessLost: (kind: 'unauthenticated' | 'forbidden') => void
}) {
  const navigate = useNavigate()
  const reducedMotion = useReducedMotion()
  const { theme } = useDidrahTheme()
  const { readSuspended, accountSession, dashboardAccessKey } = usePresentationContext()
  const readScope = usePresentationReadScope()
  const legendColors = lineChartColors(theme)
  const [metricId, setMetricId] = useState<string>()
  const [selectedRange, setSelectedRange] = useState<number>()
  const [compare, setCompare] = useState(true)
  const [dialog, setDialog] = useState<{ kind: 'evidence' | 'assistant'; snapshotId: string } | null>(null)
  const data = snapshot?.trend
  const dialogOpen = dialog !== null && dialog.snapshotId === snapshot?.snapshotId
  if (dialog !== null && !dialogOpen) setDialog(null)

  const metric = data?.metrics.find(({ id }) => id === metricId) ?? data?.metrics[0]
  const range = selectedRange ?? data?.defaultRange
  const rangeLabel = data?.ranges.find(({ value }) => value === range)?.label
  const series = metric?.series.find((item) => item.range === range)
  const rows = useMemo(() => {
    if (!series) return []
    return compare || !series.hasPrevious ? series.rows
      : series.rows.map((row) => ({ ...row, previous: null, previousDate: null }))
  }, [series, compare])
  const dashboard = accountSession?.dashboard
  const scopeId = dashboard?.scopeId
  const currentSnapshotId = dashboard?.snapshotId
  const evidenceSnapshot = snapshot?.evidenceSnapshot
  const pilotSelected = Boolean(dashboardAccessKey && dashboard?.managedScopeType === 'organization' && evidenceSnapshot &&
    metric?.id === seniorTrendPilot.measure && range === seniorTrendPilot.days && !compare)
  const pilotMetric = data?.metrics.find(item => item.id === seniorTrendPilot.measure)
  const pilotRows = pilotMetric?.series.find(item => item.range === seniorTrendPilot.days)?.rows
  const pilotRequest = useMemo<SeniorTrendChartRequest | null>(() => {
    if (!scopeId || !currentSnapshotId || !snapshot || !evidenceSnapshot || !pilotRows || !pilotMetric?.evidence ||
      pilotMetric.evidence.scopeId !== scopeId || pilotMetric.evidence.snapshotId !== evidenceSnapshot.id) return null
    return { snapshot: evidenceSnapshot, scopeId, cutoff: snapshot.dataCutoff,
      currentSnapshotId, measure: seniorTrendPilot.measure, unit: pilotMetric.unit,
      definitionId: pilotMetric.evidence.definitionId, sourceQueryId: pilotMetric.evidence.sourceQueryId, rows: pilotRows }
  }, [scopeId, currentSnapshotId, snapshot, evidenceSnapshot, pilotMetric, pilotRows])
  const [pilotRead, setPilotRead] = useState<{
    request: SeniorTrendChartRequest; authorizationKey: string; revision: number; cacheRevision: number
    result: SeniorTrendChartResult
  }>()
  const settled = pilotRead?.request === pilotRequest && pilotRead.authorizationKey === dashboardAccessKey &&
    pilotRead.revision === readScope?.revision && pilotRead.cacheRevision === readScope.cacheRevision ? pilotRead.result : undefined
  const canReadPilot = pilotSelected && !isReading && !readSuspended
  const pilotResult = canReadPilot ? settled : undefined
  const pilotEvidence = pilotResult?.kind === 'available' ? pilotResult :
    pilotResult?.kind === 'unavailable' ? pilotResult.evidence : undefined

  useLayoutEffect(() => {
    if (readSuspended) {
      setPilotRead(undefined)
      return
    }
    if (!canReadPilot || !pilotRequest || !dashboardAccessKey || !readScope || settled) return
    const request = new AbortController()
    const revision = readScope.revision
    const cacheRevision = readScope.cacheRevision
    const finish = (result: SeniorTrendChartResult) => {
      if (request.signal.aborted || revision !== readScope.revision || cacheRevision !== readScope.cacheRevision) return
      if (result.kind === 'unauthenticated' || result.kind === 'forbidden') {
        onAccessLost(result.kind)
      } else {
        setPilotRead({ request: pilotRequest, authorizationKey: dashboardAccessKey, revision, cacheRevision, result })
      }
    }
    void fetchBackendSeniorTrendChart(request.signal, pilotRequest).then(finish, () => finish({ kind: 'unavailable' }))
    return () => request.abort()
  }, [readSuspended, canReadPilot, pilotRequest, dashboardAccessKey, readScope, settled, onAccessLost])

  const hasPrevious = compare && Boolean(series?.hasPrevious)
  const comparisonNotice = compare ? series?.comparisonNotice : null
  const coverageNotice = series?.coverageNotice ?? (!series ? 'دادهٔ این بازه در دسترس نیست' : null)
  const assistant = dialog?.kind === 'assistant'
  const pilotEvidenceSuspended = pilotSelected && readSuspended && !assistant
  if (pilotEvidenceSuspended && dialog) setDialog(null)
  let presentation: ReactNode
  if (pilotResult?.kind === 'available') {
    presentation = (
      <div className="dashboard-kpi-trend">
        <div className="dashboard-chart-unit">{pilotResult.chart.unit}</div>
        <ProductCharts charts={[pilotResult.chart]} unavailable={[]} luminousArea={{
          seriesLabel: currentLabel, formatCategory: ({ id }) => shortDate(id),
        }} />
      </div>
    )
  } else if (pilotSelected) {
    presentation = pilotResult || !pilotRequest
      ? <PanelState kind="empty" title="نمودار این بازه در دسترس نیست" />
      : <PanelState kind="loading" title="در حال دریافت نمودار" />
  }

  return (
    <section className="senior-dashboard-analysis" aria-labelledby="senior-dashboard-analysis-heading">
      <Panel density="compact" surface={data || loading ? 'raised' : 'base'}>
        <SectionHeader id="senior-dashboard-analysis-heading" level={2} title="تحلیل روند شاخص‌ها" actions={data && (
          <div className="senior-dashboard-analysis-toolbar">
            <div className="senior-dashboard-compare">
              <span id="senior-dashboard-compare-label">مقایسهٔ دورهٔ قبل</span>
              <Switch size="small" checked={compare} onChange={setCompare} aria-labelledby="senior-dashboard-compare-label" />
            </div>
            <Select<number> size="small" aria-label="بازهٔ تحلیل" value={range} onChange={setSelectedRange} options={data.ranges} />
          </div>
        )} />
        {snapshot && data && metric ? <>
          <Radio.Group
            name="senior-dashboard-kpi"
            className="senior-dashboard-metric-tabs"
            aria-label="شاخص روند"
            value={metric.id}
            onChange={(event) => setMetricId(event.target.value)}
          >
            {data.metrics.map(({ id, label }) => <Radio.Button key={id} value={id}>{label}</Radio.Button>)}
          </Radio.Group>
          <TrendPlot key={snapshot.snapshotId} metric={metric} rows={rows} hasPrevious={hasPrevious} senior
            presentation={presentation} />
          {metric.reference.status !== 'available' && (
            <p className="senior-dashboard-reference-note" role="status">
              <InfoCircleOutlined aria-hidden="true" />{' '}
              {metric.name} در تاریخ مرجع <time dateTime={snapshot.referenceDate}>{fullDate(snapshot.referenceDate)}</time>
              {' · '}{missingKpiLabel(metric.reference.status)}
            </p>
          )}
          <footer className="senior-dashboard-analysis-footer">
            <div className="senior-dashboard-analysis-actions">
              <Button type="primary" icon={<ExportOutlined aria-hidden="true" />} onClick={() => setDialog({ kind: 'assistant', snapshotId: snapshot.snapshotId })}>تحلیل با دستیار</Button>
              <Button icon={<FileSearchOutlined aria-hidden="true" />} onClick={() => setDialog({ kind: 'evidence', snapshotId: snapshot.snapshotId })}>جزئیات و شواهد</Button>
            </div>
            <div className="senior-dashboard-chart-key" aria-live="polite">
              <span><i style={{ borderColor: legendColors.current }} aria-hidden="true" />{currentLabel}</span>
              {hasPrevious && <span><i className="senior-dashboard-key-previous" style={{ borderColor: legendColors.previous }} aria-hidden="true" />{previousLabel}</span>}
              {coverageNotice && <span className="senior-dashboard-comparison-note"><InfoCircleOutlined aria-hidden="true" />{coverageNotice}</span>}
              {comparisonNotice && <span className="senior-dashboard-comparison-note"><InfoCircleOutlined aria-hidden="true" />{comparisonNotice}</span>}
            </div>
          </footer>
        </> : loading ? (
          <>
            <div className="senior-dashboard-metric-tabs" aria-hidden="true">
              <Skeleton.Button size="small" /><Skeleton.Button size="small" /><Skeleton.Button size="small" />
            </div>
            <div className="dashboard-trend-plot" aria-hidden="true" />
            <div className="senior-dashboard-analysis-actions" aria-hidden="true">
              <Skeleton.Button /><Skeleton.Button />
            </div>
          </>
        ) : <p>داده‌ای برای نمایش وجود ندارد.</p>}
      </Panel>
      {snapshot && metric && !pilotEvidenceSuspended && <Modal
        title={assistant ? 'تحلیل با دستیار' : 'جزئیات و شواهد · ' + metric.name}
        open={dialogOpen}
        onCancel={() => setDialog(null)}
        footer={null}
        width={assistant ? 420 : 660}
        transitionName={reducedMotion ? '' : undefined}
        maskTransitionName={reducedMotion ? '' : undefined}
      >
        {assistant ? (
          <Button type="primary" onClick={() => void navigate('/assistant?' + new URLSearchParams({
            measure: metric.id, snapshot: snapshot.snapshotId, date: snapshot.referenceDate,
          }))}>تحلیل شاخص «{metric.name}» با دستیار</Button>
        ) : pilotResult?.kind === 'conflict' ? (
          <p role="status">نسخهٔ شواهد تغییر کرده است. داشبورد را دوباره بارگیری کنید.</p>
        ) : <EvidenceTable metric={metric} rows={pilotEvidence?.rows ?? rows}
          hasPrevious={hasPrevious} snapshot={snapshot} rangeLabel={rangeLabel}
          queryId={pilotEvidence?.queryId} />}
      </Modal>}
    </section>
  )
}
