import { useMemo } from 'react'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import { ChartHost } from './ChartHost'
import type { ChartOption } from './echarts-runtime'
import './compact-history-chart.css'

export type CompactHistory = {
  /** Readings at regularly spaced intervals, oldest first. Null marks a gap. */
  values: readonly (number | null)[]
  /** Text alternative that describes the readings and their period. */
  label: string
}

export function CompactHistoryChart({ history }: { history: CompactHistory }) {
  const { colors } = useDidrahTheme()
  const option = useMemo<ChartOption | null>(() => {
    const values = history.values.map((value) => value !== null && Number.isFinite(value) ? value : null)
    if (values.filter((value) => value !== null).length < 2) return null
    return {
      animation: false,
      grid: { top: 3, bottom: 3, left: 3, right: 3 },
      xAxis: { type: 'category', show: false, boundaryGap: false, data: values.map((_, index) => index) },
      yAxis: { type: 'value', show: false, scale: true },
      series: [{
        type: 'line',
        data: values,
        connectNulls: false,
        silent: true,
        symbol: 'circle',
        symbolSize: 3,
        lineStyle: { width: 1.5, color: colors['accent-cyan-content'] },
        itemStyle: { color: colors['accent-cyan-content'] },
      }],
    }
  }, [colors, history.values])
  if (!option) return null

  return (
    <div className="didrah-compact-history" role="img" aria-label={history.label}>
      <div aria-hidden="true"><ChartHost name={history.label} option={option} /></div>
    </div>
  )
}
