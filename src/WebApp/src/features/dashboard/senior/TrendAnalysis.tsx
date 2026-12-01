import { ExportOutlined, FileSearchOutlined, InfoCircleOutlined } from '@ant-design/icons'
import { Button, Modal, Radio, Select, Switch } from 'antd'
import { useInView, useReducedMotion } from 'motion/react'
import { useMemo, useRef, useState } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { useDidrahTheme } from '../../../shared/design-system/theme/DidrahThemeProvider'
import { lineChartColors } from '../../../shared/visualization/charts/line-chart-option'
import { amount, analysisHistory, fullDate, metricIds, metrics, ranges, referenceDate, snapshot } from '../fixtures/senior-dashboard-data'
import type { HistoryRow, MetricId } from '../fixtures/senior-dashboard-data'
import { currentLabel, KpiTrend, previousLabel } from './KpiTrend'

function EvidenceTable({ metric, rows, hasPrevious }: {
  metric: MetricId
  rows: readonly HistoryRow[]
  hasPrevious: boolean
}) {
  const { name, unit } = metrics[metric]
  return (
    <div className="senior-dashboard-evidence">
      <dl>
        <div><dt>دامنه</dt><dd>کل سازمان آرکا</dd></div>
        <div><dt>تاریخ مرجع</dt><dd>{fullDate(referenceDate)}</dd></div>
        <div><dt>مقدار در تاریخ مرجع</dt><dd><bdi dir="ltr">{amount(snapshot[metric])}</bdi> {unit}</dd></div>
        <div><dt>منبع</dt><dd>پرس‌وجوی مرجع داده‌های آرکا</dd></div>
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

export function TrendAnalysis() {
  const reducedMotion = useReducedMotion()
  const { theme } = useDidrahTheme()
  const legendColors = lineChartColors(theme)
  const [metric, setMetric] = useState<MetricId>('K_ORG_NET_REV')
  const [range, setRange] = useState(30)
  const [compare, setCompare] = useState(true)
  const [dialog, setDialog] = useState<'evidence' | 'assistant' | null>(null)
  const { rows, comparisonNotice, hasPrevious } = useMemo(() => analysisHistory(metric, range, compare), [metric, range, compare])
  const chart = useRef<HTMLDivElement>(null)
  const visible = useInView(chart, { once: true, margin: '40px' })
  const hasValues = rows.some((row) => row.current !== null)
  const assistant = dialog === 'assistant'

  return (
    <section className="senior-dashboard-analysis" aria-labelledby="senior-dashboard-analysis-heading">
      <Panel density="compact" surface="raised">
        <SectionHeader id="senior-dashboard-analysis-heading" level={2} title="تحلیل روند شاخص‌ها" actions={
          <div className="senior-dashboard-analysis-toolbar">
            <div className="senior-dashboard-compare">
              <span id="senior-dashboard-compare-label">مقایسهٔ دورهٔ قبل</span>
              <Switch size="small" checked={compare} onChange={setCompare} aria-labelledby="senior-dashboard-compare-label" />
            </div>
            <Select<number> size="small" aria-label="بازهٔ تحلیل" value={range} onChange={setRange} options={ranges} />
          </div>
        } />
        <Radio.Group
          name="senior-dashboard-kpi"
          className="senior-dashboard-metric-tabs"
          aria-label="شاخص روند"
          value={metric}
          onChange={(event) => setMetric(event.target.value as MetricId)}
        >
          {metricIds.map((id) => <Radio.Button key={id} value={id}>{metrics[id].label}</Radio.Button>)}
        </Radio.Group>
        <div className="senior-dashboard-plot" ref={chart}>
          {visible && (hasValues
            ? <KpiTrend key={metric} metric={metric} rows={rows} hasPrevious={hasPrevious} />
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
      </Panel>
      <Modal
        title={assistant ? 'تحلیل با دستیار' : 'جزئیات و شواهد · ' + metrics[metric].name}
        open={dialog !== null}
        onCancel={() => setDialog(null)}
        footer={null}
        width={assistant ? 420 : 660}
        transitionName={reducedMotion ? '' : undefined}
        maskTransitionName={reducedMotion ? '' : undefined}
      >
        {assistant ? (
          <p>ارسال شاخص «{metrics[metric].name}» به دستیار در حال حاضر در دسترس نیست.</p>
        ) : <EvidenceTable {...{ metric, rows, hasPrevious }} />}
      </Modal>
    </section>
  )
}
