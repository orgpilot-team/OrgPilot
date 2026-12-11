import { Radio, Select, Switch } from 'antd'
import { Link } from 'react-router'
import { useId, useMemo, useState } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { useDidrahTheme } from '../../../shared/design-system/theme/DidrahThemeProvider'
import { lineChartColors } from '../../../shared/visualization/charts/line-chart-option'
import { dashboardRanges } from '../analytics/scoped-dashboard-model'
import type { ScopedMetric } from '../analytics/scoped-dashboard-model'
import { amount, fullDate, missingKpiLabel } from '../analytics/dashboard-format'
import { currentLabel, previousLabel } from './KpiTrend'
import { TrendPlot } from './TrendPlot'
import './scoped-trend-analysis.css'

export type TrendSelection = { metricId?: string; range: number }

export function ScopedTrendAnalysis({ metrics, selection, onSelectionChange, headingLevel = 3 }: {
  metrics: readonly ScopedMetric[]
  selection: TrendSelection
  onSelectionChange: (selection: TrendSelection) => void
  headingLevel?: 2 | 3
}) {
  const headingId = useId()
  const { theme } = useDidrahTheme()
  const colors = lineChartColors(theme)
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
  if (!metric || !series) return null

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
          {metrics.map(({ id, label }) => <Radio.Button key={id} value={id} title={label}>{label}</Radio.Button>)}
        </Radio.Group>
        <TrendPlot metric={metric} rows={rows} hasPrevious={hasPrevious} />
        <div className="dashboard-scoped-trend-key" aria-live="polite">
          <span><i style={{ borderColor: colors.current }} aria-hidden="true" />{currentLabel}</span>
          {hasPrevious && <span><i style={{ borderColor: colors.previous }} aria-hidden="true" />{previousLabel}</span>}
          {series.coverageNotice && <span>{series.coverageNotice}</span>}
          {compare && series.comparisonNotice && <span>{series.comparisonNotice}</span>}
        </div>
        {metric.evidence && <Link to={'/assistant?' + new URLSearchParams({measure:metric.id,
          scope:metric.evidence.scopeId,snapshot:metric.evidence.snapshotId})}>تحلیل با دستیار</Link>}
        <details open={showTable} onToggle={(event) => setShowTable(event.currentTarget.open)}>
          <summary>جدول داده‌های روند</summary>
          {showTable && <div className="dashboard-trend-table didrah-scrollbar" role="region" tabIndex={0} aria-label="جدول داده‌های روند">
            {metric.evidence && <dl>
              <div><dt>نسخهٔ داده‌ها</dt><dd><bdi dir="ltr">{metric.evidence.snapshotId}</bdi></dd></div>
              <div><dt>شناسهٔ دامنه</dt><dd><bdi dir="ltr">{metric.evidence.scopeId}</bdi></dd></div>
              <div><dt>نسخهٔ تعریف شاخص</dt><dd><bdi dir="ltr">{metric.evidence.definitionId}</bdi></dd></div>
              <div><dt>کوئری مرجع</dt><dd><bdi dir="ltr">{metric.evidence.sourceQueryId}</bdi></dd></div>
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
                {[...rows].reverse().map(({ date, current, previous, previousDate, evidence, previousEvidence }) => (
                  <tr key={date}>
                    <th scope="row"><time dateTime={date}>{fullDate(date)}</time></th>
                    <td>{current.status === 'available' ? <bdi dir="ltr">{amount(current.value)}</bdi> : missingKpiLabel(current.status)}</td>
                    {metric.evidence && <td><bdi dir="ltr">{evidence?.pointId ?? '—'}</bdi></td>}
                    {hasPrevious && <>
                      <td>{previousDate && <time dateTime={previousDate}>{fullDate(previousDate)}</time>}</td>
                      <td>{previous !== null && <bdi dir="ltr">{amount(previous)}</bdi>}</td>
                    </>}
                    {hasPrevious && metric.evidence && <td><bdi dir="ltr">{previousEvidence?.pointId ?? '—'}</bdi></td>}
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
