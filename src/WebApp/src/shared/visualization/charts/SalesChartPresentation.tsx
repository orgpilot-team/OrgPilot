import type { PropsWithChildren, ReactNode } from 'react'
import { Panel, SectionHeader } from '../../design-system/patterns/Panel'
import { PanelState } from '../../design-system/patterns/PanelState'
import type { ChartFrameRate } from './chart-motion'
import type { SalesChartValueAxis } from './chart-value-axis'
import './sales-chart.css'
import './luminous-chart.css'
export { tooltipContent } from './chart-tooltip'
export type { TooltipRow } from './chart-tooltip'

/** Supply ordered observations with stable IDs. Decimal strings retain the supplied display precision. */
export type TrendObservation = {
  id: string
  day: string
  current: string | null
  previous: string | null
  anomaly?: string
}

/** Supply ordered observations with stable branch codes and decimal strings. Null marks a missing sale. */
export type BranchObservation = { name: string; code: string; sales: string | null }

export type SalesChartAnimation = {
  enabled?: boolean
  frameRate?: ChartFrameRate
  /** Change this key to replay the entrance with the current data. */
  replayKey?: number
}

export { axisRange } from './chart-value-axis'
export type { SalesChartValueAxis } from './chart-value-axis'

export type SalesChartPresentation = {
  title: string
  description?: ReactNode
  unit: string
  accessibleName?: string
  regionLabel?: string
  className?: string
  variant?: 'default' | 'luminous'
  /** Set the Dark Mode motion preference for this chart. */
  animation?: SalesChartAnimation
  /** Set an explicit value axis instead of fitting the observations. */
  valueAxis?: SalesChartValueAxis
}

export const missing = 'ثبت نشده'

export function chartValue(value: string | null) {
  if (value === null || value.trim() === '') return null
  const numeric = Number(value)
  return Number.isFinite(numeric) ? numeric : null
}

type SalesChartPanelProps = PropsWithChildren<
  Pick<SalesChartPresentation, 'title' | 'description' | 'className' | 'regionLabel' | 'variant'>
  & { kind?: 'branch' }
>

export function SalesChartPanel({ title, description, variant, className, regionLabel, kind, children }: SalesChartPanelProps) {
  const luminousClass = kind === 'branch' && variant === 'luminous' ? 'didrah-luminous-chart didrah-luminous-chart--branch' : undefined
  const classes = [className, luminousClass].filter(Boolean).join(' ')
  const panel = (
    <Panel surface="raised" density="compact">
      <SectionHeader title={title} description={description} />
      {children}
    </Panel>
  )
  return classes || regionLabel ? <section className={classes || undefined} aria-label={regionLabel}>{panel}</section> : panel
}

export function SalesChartState({ loading, loadingTitle, emptyTitle }: { loading: boolean; loadingTitle: string; emptyTitle: string }) {
  return loading ? <PanelState kind="loading" title={loadingTitle} /> : <PanelState kind="empty" title={emptyTitle} />
}
