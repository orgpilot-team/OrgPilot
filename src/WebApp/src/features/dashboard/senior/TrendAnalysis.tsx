import { ExportOutlined, FileSearchOutlined, InfoCircleOutlined } from '@ant-design/icons'
import { Button, Modal, Radio, Select, Skeleton, Switch } from 'antd'
import { useReducedMotion } from 'motion/react'
import { useMemo, useState, type ReactNode } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { ProductChartReferenceEvidence } from '../../../shared/visualization/charts/ProductCharts'
import { useAssistantPanel } from '../../../app/shell/assistant-panel-context'
import { currentLabel, previousLabel } from '../components/KpiTrend'
import { TrendMetricButton, TrendPlot } from '../components/TrendPlot'
import { DashboardTrendPresentation, useDashboardTrendChart } from '../components/DashboardTrendPresentation'
import type { HistoryRow, TrendMetric } from '../analytics/dashboard-analytics-model'
import { amount, fullDate, missingKpiLabel } from '../analytics/dashboard-format'
import type { SeniorDashboardData } from './senior-dashboard-model'

function EvidenceTable({ metric, rows, hasPrevious, snapshot, rangeLabel, queryId, referenceEvidence }: {
  metric: TrendMetric
  rows: readonly HistoryRow[]
  hasPrevious: boolean
  snapshot: SeniorDashboardData
  rangeLabel: string | undefined
  queryId?: string
  referenceEvidence?: ReactNode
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
                {hasPrevious && metric.evidence && <td>
                  <bdi dir="ltr">{row.previousEvidence?.pointId ?? '—'}</bdi>
                  {row.previousEvidence && <small> · <bdi dir="ltr">{row.previousEvidence.readQueryId}</bdi></small>}
                </td>}
              </tr>
            ))}
          </tbody>
        </table>
        {referenceEvidence}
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
  const { openAssistant } = useAssistantPanel()
  const reducedMotion = useReducedMotion()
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
  const hasPrevious = compare && Boolean(series?.hasPrevious)
  const { selected, result, readSuspended } = useDashboardTrendChart(snapshot, metric, rows, range, hasPrevious, isReading, onAccessLost)
  const evidence = result?.kind === 'available' ? result : result?.kind === 'unavailable' ? result.evidence : undefined
  const comparisonNotice = compare ? series?.comparisonNotice : null
  const coverageNotice = series?.coverageNotice ?? (!series ? 'دادهٔ این بازه در دسترس نیست' : null)
  const assistant = dialog?.kind === 'assistant'
  const evidenceSuspended = selected && readSuspended && !assistant
  if (evidenceSuspended && dialog) setDialog(null)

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
            {data.metrics.map((entry) => <TrendMetricButton key={entry.id} metric={entry} />)}
          </Radio.Group>
          <TrendPlot key={snapshot.snapshotId} metric={metric} rows={rows} hasPrevious={hasPrevious} senior
            presentation={selected ? <DashboardTrendPresentation result={result} showEvidence={false} /> : undefined} />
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
            <div className="senior-dashboard-chart-notices" aria-live="polite">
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
      {snapshot && metric && !evidenceSuspended && <Modal
        title={assistant ? 'تحلیل با دستیار' : 'جزئیات و شواهد · ' + metric.name}
        open={dialogOpen}
        onCancel={() => setDialog(null)}
        footer={null}
        width={assistant ? 420 : 660}
        transitionName={reducedMotion ? '' : undefined}
        maskTransitionName={reducedMotion ? '' : undefined}
      >
        {assistant ? (
          <Button type="primary" onClick={() => {
            setDialog(null)
            const params = new URLSearchParams({ measure: metric.id, snapshot: snapshot.snapshotId })
            if (metric.evidence?.scopeId) params.set('scope', metric.evidence.scopeId)
            openAssistant(params)
          }}>تحلیل شاخص «{metric.name}» با دستیار</Button>
        ) : result?.kind === 'conflict' ? (
          <p role="status">نسخهٔ شواهد تغییر کرده است. داشبورد را دوباره بارگیری کنید.</p>
        ) : <EvidenceTable metric={metric} rows={evidence?.rows ?? rows}
          hasPrevious={hasPrevious} snapshot={snapshot} rangeLabel={rangeLabel}
          queryId={evidence?.queryId} referenceEvidence={result?.kind === 'available' &&
            <ProductChartReferenceEvidence chart={result.chart} references={result.presentation?.references} formatDate={fullDate} />} />}
      </Modal>}
    </section>
  )
}
