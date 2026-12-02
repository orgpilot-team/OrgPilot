import { ExportOutlined, FileSearchOutlined, InfoCircleOutlined } from '@ant-design/icons'
import { Button, Modal, Radio, Select, Switch } from 'antd'
import { useInView, useReducedMotion } from 'motion/react'
import { useMemo, useRef, useState } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { useDidrahTheme } from '../../../shared/design-system/theme/DidrahThemeProvider'
import { lineChartColors } from '../../../shared/visualization/charts/line-chart-option'
import { currentLabel, KpiTrend, previousLabel } from './KpiTrend'
import { amount, fullDate } from './senior-dashboard-model'
import type { HistoryRow, TrendData, TrendMetric } from './senior-dashboard-model'

function EvidenceTable({ metric, rows, hasPrevious, evidenceScope, evidenceSource, referenceDate }: {
  metric: TrendMetric
  rows: readonly HistoryRow[]
  hasPrevious: boolean
  evidenceScope: string
  evidenceSource: string
  referenceDate: string
}) {
  const { name, unit, referenceValue } = metric
  return (
    <div className="senior-dashboard-evidence">
      <dl>
        <div><dt>دامنه</dt><dd>{evidenceScope}</dd></div>
        <div><dt>تاریخ مرجع</dt><dd>{fullDate(referenceDate)}</dd></div>
        <div><dt>مقدار در تاریخ مرجع</dt><dd><bdi dir="ltr">{amount(referenceValue)}</bdi> {unit}</dd></div>
        <div><dt>منبع</dt><dd>{evidenceSource}</dd></div>
      </dl>
      <div className="senior-dashboard-evidence-scroll didrah-scrollbar" tabIndex={0} role="region" aria-label="جدول روند شاخص">
        <table>
          <caption>{name} · {unit}</caption>
          <thead>
            <tr>
              <th scope="col">تاریخ</th>
              <th scope="col">{currentLabel}</th>
              {hasPrevious && <th scope="col">تاریخ دورهٔ قبل</th>}
              {hasPrevious && <th scope="col">{previousLabel}</th>}
            </tr>
          </thead>
          <tbody>
            {[...rows].reverse().map((row) => (
              <tr key={row.date}>
                <th scope="row"><time dateTime={row.date}>{fullDate(row.date)}</time></th>
                <td>{row.current === null ? 'ثبت نشده' : <bdi dir="ltr">{amount(row.current)}</bdi>}</td>
                {hasPrevious && <td>{row.previousDate && fullDate(row.previousDate)}</td>}
                {hasPrevious && <td>{row.previous === null ? 'ثبت نشده' : <bdi dir="ltr">{amount(row.previous)}</bdi>}</td>}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

export function TrendAnalysis({ data, referenceDate }: { data: TrendData | undefined; referenceDate: string | undefined }) {
  const reducedMotion = useReducedMotion()
  const { theme } = useDidrahTheme()
  const legendColors = lineChartColors(theme)
  const [metricId, setMetricId] = useState<string>()
  const [selectedRange, setSelectedRange] = useState<number>()
  const [compare, setCompare] = useState(true)
  const [dialog, setDialog] = useState<'evidence' | 'assistant' | null>(null)
  const metric = data?.metrics.find(({ id }) => id === metricId) ?? data?.metrics[0]
  const range = selectedRange ?? data?.defaultRange
  const series = metric?.series.find((item) => item.range === range)
  const rows = useMemo(() => {
    if (!series) return []
    return compare || !series.hasPrevious ? series.rows
      : series.rows.map((row) => ({ ...row, previous: null, previousDate: null }))
  }, [series, compare])
  const hasPrevious = compare && Boolean(series?.hasPrevious)
  const comparisonNotice = compare ? series?.comparisonNotice : null
  const chart = useRef<HTMLDivElement>(null)
  const visible = useInView(chart, { once: true, margin: '40px' })
  const hasValues = rows.some((row) => row.current !== null)
  const assistant = dialog === 'assistant'

  return (
    <section className="senior-dashboard-analysis" aria-labelledby="senior-dashboard-analysis-heading">
      <Panel density="compact" surface={data ? 'raised' : 'base'}>
        <SectionHeader id="senior-dashboard-analysis-heading" level={2} title="تحلیل روند شاخص‌ها" actions={data && (
          <div className="senior-dashboard-analysis-toolbar">
            <div className="senior-dashboard-compare">
              <span id="senior-dashboard-compare-label">مقایسهٔ دورهٔ قبل</span>
              <Switch size="small" checked={compare} onChange={setCompare} aria-labelledby="senior-dashboard-compare-label" />
            </div>
            <Select<number> size="small" aria-label="بازهٔ تحلیل" value={range} onChange={setSelectedRange} options={data.ranges} />
          </div>
        )} />
        {data && metric ? <>
          <Radio.Group
            name="senior-dashboard-kpi"
            className="senior-dashboard-metric-tabs"
            aria-label="شاخص روند"
            value={metric.id}
            onChange={(event) => setMetricId(event.target.value)}
          >
            {data.metrics.map(({ id, label }) => <Radio.Button key={id} value={id}>{label}</Radio.Button>)}
          </Radio.Group>
          <div className="senior-dashboard-plot" ref={chart}>
            {visible && (hasValues
              ? <KpiTrend key={metric.id} metric={metric} rows={rows} hasPrevious={hasPrevious} />
              : <PanelState kind="empty" title="داده‌ای برای این بازه وجود ندارد" />)}
          </div>
          <footer className="senior-dashboard-analysis-footer">
            <div className="senior-dashboard-analysis-actions">
              <Button type="primary" icon={<ExportOutlined aria-hidden="true" />} onClick={() => setDialog('assistant')}>تحلیل با دستیار</Button>
              <Button icon={<FileSearchOutlined aria-hidden="true" />} onClick={() => setDialog('evidence')}>جزئیات و شواهد</Button>
            </div>
            <div className="senior-dashboard-chart-key" aria-live="polite">
              <span><i style={{ borderColor: legendColors.current }} aria-hidden="true" />{currentLabel}</span>
              {hasPrevious && <span><i className="senior-dashboard-key-previous" style={{ borderColor: legendColors.previous }} aria-hidden="true" />{previousLabel}</span>}
              {comparisonNotice && <span className="senior-dashboard-comparison-note"><InfoCircleOutlined aria-hidden="true" />{comparisonNotice}</span>}
            </div>
          </footer>
        </> : <p>داده‌ای برای نمایش وجود ندارد.</p>}
      </Panel>
      {data && metric && referenceDate && <Modal
        title={assistant ? 'تحلیل با دستیار' : 'جزئیات و شواهد · ' + metric.name}
        open={dialog !== null}
        onCancel={() => setDialog(null)}
        footer={null}
        width={assistant ? 420 : 660}
        transitionName={reducedMotion ? '' : undefined}
        maskTransitionName={reducedMotion ? '' : undefined}
      >
        {assistant ? (
          <p>ارسال شاخص «{metric.name}» به دستیار در حال حاضر در دسترس نیست.</p>
        ) : <EvidenceTable metric={metric} rows={rows} hasPrevious={hasPrevious} referenceDate={referenceDate}
          evidenceScope={data.evidenceScope} evidenceSource={data.evidenceSource} />}
      </Modal>}
    </section>
  )
}
