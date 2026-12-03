import type { LineSeriesOption } from 'echarts/charts'
import type { TooltipComponentOption } from 'echarts/components'
import { useMemo } from 'react'
import { useDidrahTheme } from '../../../shared/design-system/theme/DidrahThemeProvider'
import type { ChartOption } from '../../../shared/visualization/charts/echarts-runtime'
import { LineChart } from '../../../shared/visualization/charts/LineChart'
import { lineChartColors } from '../../../shared/visualization/charts/line-chart-option'
import { axisRange, chartValue, tooltipContent } from '../../../shared/visualization/charts/SalesChartPresentation'
import type { TooltipRow } from '../../../shared/visualization/charts/SalesChartPresentation'
import { amount, missingKpiLabel, shortDate } from '../analytics/dashboard-format'
import type { HistoryRow, TrendMetric } from '../analytics/dashboard-analytics-model'
import './dashboard-trend.css'

export const currentLabel = 'دورهٔ انتخاب‌شده'
export const previousLabel = 'دورهٔ قبل'

type TrendProps = { metric: Pick<TrendMetric, 'id' | 'name' | 'unit'>; rows: readonly HistoryRow[]; hasPrevious: boolean }
type TooltipFormatter = Exclude<NonNullable<TooltipComponentOption['formatter']>, string>
export function KpiTrend({ metric: { id, name, unit }, rows, hasPrevious }: TrendProps) {
  const { theme } = useDidrahTheme()

  const model = useMemo(() => {
    const colors = lineChartColors(theme)
    const observations = rows.map((row) => ({ ...row, id: row.date, day: shortDate(row.date) }))
    const accepted = {
      current: rows.map((row) => chartValue(row.current.value)),
      previous: rows.map((row) => chartValue(row.previous)),
    }
    const range = axisRange([...accepted.current, ...accepted.previous])
    const formatter: TooltipFormatter = (params) => {
      const point = Array.isArray(params) ? params[0] : params
      const row = observations[point?.dataIndex]
      if (!row) return ''

      const values: TooltipRow[] = [{
        label: currentLabel + ' · ' + row.day,
        value: row.current.status === 'available' ? amount(row.current.value) : null,
        missingLabel: row.current.status === 'available' ? undefined : missingKpiLabel(row.current.status),
        color: row.current.status === 'available' ? colors.current : undefined,
      }]
      if (row.previousDate) {
        values.push({
          label: previousLabel + ' · ' + shortDate(row.previousDate),
          value: row.previous === null ? null : amount(row.previous),
          color: colors.previous,
        })
      }
      return tooltipContent(name + ' · ' + unit, values)
    }
    const series: LineSeriesOption[] = [{
      id: 'current', name: currentLabel, type: 'line', data: accepted.current,
    }]
    if (hasPrevious) {
      series.push({
        id: 'previous', name: previousLabel, type: 'line', data: accepted.previous,
      })
    }
    const grid = { top: 14, bottom: 28, left: 21, right: 58 }
    const option: ChartOption = {
      grid,
      tooltip: { formatter },
      xAxis: {
        type: 'category', boundaryGap: false, data: observations.map((row) => row.id),
        axisLabel: {
          formatter: (_date: string, index: number) => observations[index].day,
          interval: Math.max(0, Math.ceil((observations.length - 1) / 9) - 1),
          hideOverlap: true, showMinLabel: true, showMaxLabel: true, margin: 9,
        },
      },
      yAxis: {
        type: 'value', position: 'right', ...range,
        axisLabel: { formatter: (value: number) => amount(value) },
      },
      series,
    }
    return {
      option,
      accepted,
      identity: JSON.stringify(rows),
      structure: JSON.stringify([id, range, hasPrevious, rows.map((row) => [row.date, row.current.value === null, row.previous === null])]),
    }
  }, [id, name, unit, rows, hasPrevious, theme])

  return (
    <LineChart className="dashboard-kpi-trend" name={'روند ' + name + '، ' + unit} {...model}>
      <div className="dashboard-chart-unit">{unit}</div>
    </LineChart>
  )
}
