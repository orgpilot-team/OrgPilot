import type { BarSeriesOption, LineSeriesOption } from 'echarts/charts'
import type { TooltipComponentOption } from 'echarts/components'
import { useMemo } from 'react'
import { fullDate } from '../../../../shared/design-system/patterns/reference-date-format'
import { useDidrahTheme } from '../../../../shared/design-system/theme/DidrahThemeProvider'
import { ChartHost } from '../../../../shared/visualization/charts/ChartHost'
import { chartThemes } from '../../../../shared/visualization/charts/chart-theme'
import { tooltipContent } from '../../../../shared/visualization/charts/chart-tooltip'
import { axisRange } from '../../../../shared/visualization/charts/chart-value-axis'
import { luminousColumn } from '../../../../shared/visualization/charts/luminous-branch-sales'
import type { ChartOption } from '../../../../shared/visualization/charts/echarts-runtime'
import { formatHomeNumber } from '../../home-format'
import { chartNumber, impactChartData } from '../../senior/home-impact'
import { impactNumber, ImpactValue } from './DecisionImpactItem'
import type { TargetKpi } from './DecisionImpactItem'

const axisDate = new Intl.DateTimeFormat('fa-IR', { month: 'short', day: 'numeric', timeZone: 'UTC' })
const startLabel = 'آغاز سنجش'
const targetLabel = 'مقدار هدف'
const observedLabel = 'مقدار ثبت‌شده'
type TooltipFormatter = Exclude<NonNullable<TooltipComponentOption['formatter']>, string>

function createChart(kpi: TargetKpi, measurementStart: string | null, theme: keyof typeof chartThemes) {
  const style = chartThemes[theme]
  const data = impactChartData(kpi, measurementStart)
  if (!data) return null
  const { start, hasTrend, trend, points, baseline, observed } = data
  const limit = kpi.chartTarget ?? kpi.target?.threshold
  const target = chartNumber(limit)
  const datedRows = trend.map(row => ({ ...row, label: fullDate(row.date) }))
  const rows = hasTrend ? datedRows : [
    { label: 'پایه', value: baseline, reading: kpi.baseline },
    { label: 'پس از اجرا', value: observed, reading: kpi.observed },
  ]
  const dates = new Map(datedRows.map(row => [row.timestamp, row]))
  const formatter: TooltipFormatter = (params) => {
    const point = Array.isArray(params) ? params[0] : params
    const row = hasTrend && Array.isArray(point?.value) ? dates.get(Number(point.value[0])) : rows[point?.dataIndex]
    if (!row) return ''
    return tooltipContent(kpi.name ?? '', [
      { label: row.label, value: row.reading === null ? null : `${formatHomeNumber(row.reading)} ${kpi.unit}`, color: style.primary },
      ...(limit != null ? [{ label: targetLabel, value: `${formatHomeNumber(limit)} ${kpi.unit}`, color: style.target }] : []),
    ])
  }
  const reference: LineSeriesOption['markLine'] = {
    symbol: 'none',
    silent: true,
    label: { show: false },
    lineStyle: { type: 'dashed', color: style.target },
    data: [
      ...(target === null ? [] : [{ name: targetLabel, yAxis: target }]),
      ...(hasTrend ? [{ name: startLabel, xAxis: start, lineStyle: { type: 'dotted' as const, color: style.comparison } }] : []),
    ],
  }
  const series: LineSeriesOption | BarSeriesOption = hasTrend ? {
    type: 'line',
    name: observedLabel,
    data: points,
    connectNulls: false,
    symbol: 'circle',
    symbolSize: 6,
    lineStyle: { color: style.primary, width: 2 },
    itemStyle: { color: style.primary },
    markLine: reference,
  } : {
    ...luminousColumn(rows.map(({ value }) => value), theme, style.primary, false),
    name: observedLabel,
    markLine: reference,
  }
  const option: ChartOption = {
    animation: false,
    useUTC: true,
    grid: { top: 18, bottom: 26, left: 20, right: 46 },
    tooltip: { trigger: 'axis', renderMode: 'html', confine: true, formatter },
    xAxis: hasTrend ? {
      type: 'time',
      min: ({ min }) => Math.min(min, start),
      max: ({ max }) => Math.max(max, start),
      splitNumber: 4,
      axisLabel: { formatter: (value: number) => axisDate.format(value), hideOverlap: true },
    } : {
      type: 'category',
      data: rows.map(({ label }) => label),
    },
    yAxis: {
      type: 'value',
      position: 'right',
      ...axisRange([...rows.map(({ value }) => value), target]),
      axisLabel: { formatter: impactNumber },
      splitLine: { lineStyle: { type: 'dashed', color: style.colors['border-subtle'] } },
    },
    series: [series],
  }
  return { option, rows, hasTrend, style }
}

export default function DecisionImpactChart({ kpi, measurementStart }: { kpi: TargetKpi; measurementStart: string | null }) {
  const { theme } = useDidrahTheme()
  const chart = useMemo(() => createChart(kpi, measurementStart, theme), [kpi, measurementStart, theme])

  if (!chart) return <p className="hm-impact-drawer__note">دادهٔ کافی برای نمایش نمودار مقایسه وجود ندارد.</p>

  return (
    <div className="hm-impact-chart">
      <div className="hm-impact-chart__legend">
        <span><i style={{ borderColor: chart.style.primary }} aria-hidden="true" />{observedLabel} ({kpi.unit})</span>
        {(kpi.chartTarget ?? kpi.target?.threshold) != null &&
          <span><i style={{ borderColor: chart.style.target }} aria-hidden="true" />{targetLabel}</span>}
        {chart.hasTrend && <span><i style={{ borderColor: chart.style.comparison }} aria-hidden="true" />{startLabel}</span>}
      </div>
      <ChartHost name={`${chart.hasTrend ? 'روند' : 'مقایسهٔ قبل و بعد'} ${kpi.name}، ${kpi.unit}`} option={chart.option} />
      <details className="hm-impact-chart__data">
        <summary>داده‌های نمودار</summary>
        <table>
          <caption>{kpi.name} ({kpi.unit})</caption>
          <thead><tr><th scope="col">{chart.hasTrend ? 'تاریخ' : 'دوره'}</th><th scope="col">{observedLabel}</th></tr></thead>
          <tbody>
            {chart.rows.map(({ label, reading }) => (
              <tr key={label}><th scope="row">{label}</th><td><ImpactValue value={reading} /></td></tr>
            ))}
          </tbody>
        </table>
      </details>
    </div>
  )
}
