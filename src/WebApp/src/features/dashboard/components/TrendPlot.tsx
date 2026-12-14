import { useInView } from 'motion/react'
import { useRef, type ReactNode } from 'react'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { KpiTrend } from './KpiTrend'
import type { HistoryRow, TrendMetric } from '../analytics/dashboard-analytics-model'

export function TrendPlot({ metric, rows, hasPrevious, senior = false, presentation }: {
  metric: TrendMetric
  rows: readonly HistoryRow[]
  hasPrevious: boolean
  senior?: boolean
  presentation?: ReactNode
}) {
  const chart = useRef<HTMLDivElement>(null)
  const visible = useInView(chart, { once: true, margin: senior ? '40px' : '0px' })
  const hasValues = rows.some((row) => row.current.status === 'available')

  return (
    <div className="dashboard-trend-plot" ref={chart}>
      {visible && (presentation ?? (hasValues
        ? <KpiTrend key={senior ? metric.id : undefined} metric={metric} rows={rows} hasPrevious={hasPrevious} />
        : <PanelState kind="empty" title="داده‌ای برای این بازه وجود ندارد" />))}
    </div>
  )
}
