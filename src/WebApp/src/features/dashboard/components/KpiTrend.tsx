import type { LineSeriesOption } from 'echarts/charts'
import type { TooltipComponentOption } from 'echarts/components'
import { useMemo } from 'react'
import { exactChartValue } from '../../../shared/api/presentation-validation'
import { useDidrahTheme } from '../../../shared/design-system/theme/DidrahThemeProvider'
import type { ChartOption } from '../../../shared/visualization/charts/echarts-runtime'
import { LineChart } from '../../../shared/visualization/charts/LineChart'
import { ChartLegend } from '../../../shared/visualization/charts/ProductCharts'
import { lineChartColors } from '../../../shared/visualization/charts/line-chart-option'
import { axisRange, tooltipContent } from '../../../shared/visualization/charts/SalesChartPresentation'
import type { TooltipRow } from '../../../shared/visualization/charts/SalesChartPresentation'
import { amount, missingKpiLabel, shortDate } from '../analytics/dashboard-format'
import type { HistoryRow, TrendMetric } from '../analytics/dashboard-analytics-model'
import './dashboard-trend.css'

export const currentLabel = 'دورهٔ انتخاب‌شده'
export const previousLabel = 'دورهٔ قبل'

type TrendProps = { metric: Pick<TrendMetric, 'id' | 'name' | 'unit'>; rows: readonly HistoryRow[]; hasPrevious: boolean; senior?: boolean }
type TooltipFormatter = Exclude<NonNullable<TooltipComponentOption['formatter']>, string>
export function KpiTrend({ metric: { id, name, unit }, rows, hasPrevious, senior = false }: TrendProps) {
  const { theme } = useDidrahTheme()

  const model = useMemo(() => {
    const colors = lineChartColors(theme)
    const observations = rows.map((row) => ({ ...row, id: row.date, day: shortDate(row.date) }))
    const accepted = {
      current: rows.map((row) => exactChartValue(row.current.value)),
      previous: hasPrevious ? rows.map((row) => exactChartValue(row.previous)) : [],
    }
    const precise = rows.every((row, index) => (row.current.value === null || accepted.current[index] !== null) &&
      (!hasPrevious || row.previous === null || accepted.previous[index] !== null))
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
        type: 'category', inverse: senior, boundaryGap: false, data: observations.map((row) => row.id),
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
      precise,
      legend: [
        { label: currentLabel, color: colors.current },
        ...(hasPrevious ? [{ label: previousLabel, color: colors.previous,
          stroke: theme === 'light' ? 'dashed' as const : undefined }] : []),
      ],
      identity: JSON.stringify(rows),
      structure: JSON.stringify([id, range, hasPrevious, rows.map((row) => [row.date, row.current.value === null, row.previous === null])]),
    }
  }, [id, name, unit, rows, hasPrevious, senior, theme])

  const { precise, legend, ...chart } = model
  if (!precise) return <p role="status">نمایش دقیق نمودار ممکن نیست. مقدارهای دقیق در جدول داده‌ها آمده‌اند.</p>
  return (
    <div className="dashboard-kpi-trend">
      <LineChart name={'روند ' + name + '، ' + unit}
        revealDirection={senior ? 'right-to-left' : 'left-to-right'} {...chart}>
        <div className="dashboard-chart-unit">{unit}</div>
      </LineChart>
      <ChartLegend items={legend} />
    </div>
  )
}
