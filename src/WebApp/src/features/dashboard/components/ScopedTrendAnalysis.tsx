import { Button, Radio, Select, Switch } from 'antd'
import { useId, useMemo, useState } from 'react'
import { useAssistantPanel } from '../../../app/shell/assistant-panel-context'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { dashboardRanges } from '../analytics/scoped-dashboard-model'
import type { ScopedMetric } from '../analytics/scoped-dashboard-model'
import type { AnalyticalSnapshot } from '../analytics/dashboard-analytics-model'
import { amount, fullDate, missingKpiLabel } from '../analytics/dashboard-format'
import { currentLabel, previousLabel } from './KpiTrend'
import { TrendMetricButton, TrendPlot } from './TrendPlot'
import { DashboardTrendPresentation, useDashboardTrendChart } from './DashboardTrendPresentation'
import './scoped-trend-analysis.css'

export type TrendSelection = { metricId?: string; range: number }

export function ScopedTrendAnalysis({ metrics, selection, onSelectionChange, snapshot, onAccessLost, headingLevel = 3 }: {
  metrics: readonly ScopedMetric[]
  selection: TrendSelection
  onSelectionChange: (selection: TrendSelection) => void
  snapshot?: AnalyticalSnapshot
  onAccessLost?: (kind: 'unauthenticated' | 'forbidden') => void
  headingLevel?: 2 | 3
}) {
  const { openAssistant } = useAssistantPanel()
  const headingId = useId()
  const [compare, setCompare] = useState(true)
  const [showTable, setShowTable] = useState(false)
  const metric = metrics.find(({ id }) => id === selection.metricId) ?? metrics[0]
  const series = metric?.series.find(({ range }) => range === selection.range)
  const hasPrevious = compare && Boolean(series?.hasPrevious)
  const rows = useMemo(() => {
    if (!series) return []
    return compare || !series.hasPrevious ? series.rows
      : series.rows.map((row) => ({ ...row, previous: null, previousDate: null }))
  }, [series, compare])
  const { selected, result, readSuspended } = useDashboardTrendChart(snapshot, metric, rows, selection.range,
    hasPrevious, false, onAccessLost)
  const evidence = result?.kind === 'available' ? result : result?.kind === 'unavailable' ? result.evidence : undefined
  if (!metric || !series || readSuspended) return null

  return (
    <section className="dashboard-scoped-trend" aria-labelledby={headingId}>
      <Panel surface="raised" density="compact">
        <SectionHeader id={headingId} title="تحلیل روند شاخص‌ها" level={headingLevel} actions={(
          <div className="dashboard-scoped-trend-toolbar">
            <div className="dashboard-scoped-trend-compare">
              <span id={`${headingId}-compare`}>مقایسهٔ دورهٔ قبل</span>
              <Switch size="small" aria-labelledby={`${headingId}-compare`} checked={compare} onChange={setCompare} />
            </div>
            <Select aria-label="بازهٔ تحلیل" size="small" value={selection.range} options={dashboardRanges}
              onChange={(range) => onSelectionChange({ ...selection, range })} />
          </div>
        )} />
        <Radio.Group className="dashboard-scoped-trend-metric-buttons" role="radiogroup" name={`${headingId}-metric`}
          aria-label="شاخص روند" value={metric.id}
          onChange={(event) => onSelectionChange({ ...selection, metricId: event.target.value })}>
          {metrics.map((entry) => <TrendMetricButton key={entry.id} metric={entry} />)}
        </Radio.Group>
        <TrendPlot metric={metric} rows={rows} hasPrevious={hasPrevious}
          presentation={selected ? <DashboardTrendPresentation result={result} /> : undefined} />
        <div className="dashboard-scoped-trend-notices" aria-live="polite">
          {series.coverageNotice && <span>{series.coverageNotice}</span>}
          {compare && series.comparisonNotice && <span>{series.comparisonNotice}</span>}
        </div>
        {metric.evidence && <Button type="link" onClick={() => openAssistant(new URLSearchParams({
          measure:metric.id,scope:metric.evidence!.scopeId,snapshot:metric.evidence!.snapshotId,
        }))}>تحلیل با دستیار</Button>}
        <details open={showTable} onToggle={(event) => setShowTable(event.currentTarget.open)}>
          <summary>جدول داده‌های روند</summary>
          {showTable && <div className="dashboard-trend-table didrah-scrollbar" role="region" tabIndex={0} aria-label="جدول داده‌های روند">
            {metric.evidence && <dl>
              <div><dt>نسخهٔ داده‌ها</dt><dd><bdi dir="ltr">{metric.evidence.snapshotId}</bdi></dd></div>
              <div><dt>شناسهٔ دامنه</dt><dd><bdi dir="ltr">{metric.evidence.scopeId}</bdi></dd></div>
              <div><dt>نسخهٔ تعریف شاخص</dt><dd><bdi dir="ltr">{metric.evidence.definitionId}</bdi></dd></div>
              <div><dt>کوئری مرجع</dt><dd><bdi dir="ltr">{metric.evidence.sourceQueryId}</bdi></dd></div>
              {evidence && <div><dt>شناسهٔ خواندن شواهد</dt><dd><bdi dir="ltr">{evidence.queryId}</bdi></dd></div>}
            </dl>}
            <table>
              <caption>{metric.name} · {metric.unit}</caption>
              <thead><tr>
                <th scope="col">تاریخ</th><th scope="col">{currentLabel}</th>
                {metric.evidence && <th scope="col">شناسهٔ شاهد</th>}
                {hasPrevious && <><th scope="col">تاریخ دورهٔ قبل</th><th scope="col">{previousLabel}</th></>}
                {hasPrevious && metric.evidence && <th scope="col">شاهد دورهٔ قبل</th>}
              </tr></thead>
              <tbody>
                {[...(evidence?.rows ?? rows)].reverse().map(({ date, current, previous, previousDate, evidence, previousEvidence }) => (
                  <tr key={date}>
                    <th scope="row"><time dateTime={date}>{fullDate(date)}</time></th>
                    <td>{current.status === 'available' ? <bdi dir="ltr">{amount(current.value)}</bdi> : missingKpiLabel(current.status)}</td>
                    {metric.evidence && <td><bdi dir="ltr">{evidence?.pointId ?? '—'}</bdi></td>}
                    {hasPrevious && <>
                      <td>{previousDate && <time dateTime={previousDate}>{fullDate(previousDate)}</time>}</td>
                      <td>{previous !== null && <bdi dir="ltr">{amount(previous)}</bdi>}</td>
                    </>}
                    {hasPrevious && metric.evidence && <td>
                      <bdi dir="ltr">{previousEvidence?.pointId ?? '—'}</bdi>
                      {previousEvidence && <small> · <bdi dir="ltr">{previousEvidence.readQueryId}</bdi></small>}
                    </td>}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>}
        </details>
      </Panel>
    </section>
  )
}
