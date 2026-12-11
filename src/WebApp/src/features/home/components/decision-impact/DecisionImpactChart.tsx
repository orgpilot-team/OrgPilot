import type { BarSeriesOption, LineSeriesOption } from 'echarts/charts'
import type { TooltipComponentOption } from 'echarts/components'
import { useMemo } from 'react'
import { fullDate } from '../../../../shared/design-system/patterns/reference-date-format'
import { useDidrahTheme } from '../../../../shared/design-system/theme/DidrahThemeProvider'
import { ChartHost } from '../../../../shared/visualization/charts/ChartHost'
import { chartThemes } from '../../../../shared/visualization/charts/chart-theme'
import { tooltipContent } from '../../../../shared/visualization/charts/chart-tooltip'
import { axisRange } from '../../../../shared/visualization/charts/chart-value-axis'
import type { ChartOption } from '../../../../shared/visualization/charts/echarts-runtime'
import { impactNumber, ImpactValue } from './DecisionImpactItem'
import type { TargetKpi } from './DecisionImpactItem'

const axisDate = new Intl.DateTimeFormat('fa-IR', { month: 'short', day: 'numeric', timeZone: 'UTC' })
const startLabel = 'آغاز سنجش'
const targetLabel = 'مقدار هدف'
const observedLabel = 'مقدار ثبت‌شده'
type TooltipFormatter = Exclude<NonNullable<TooltipComponentOption['formatter']>, string>

function createChart(kpi: TargetKpi, measurementStart: string | null, theme: keyof typeof chartThemes) {
  const style = chartThemes[theme]
  const start = measurementStart ? Date.parse(measurementStart) : NaN
  const trend = (kpi.observations ?? []).map(({ date, value }) => ({
    date, timestamp: Date.parse(date), value: Number.isFinite(value) ? value : null,
  })).filter(({ timestamp }) => Number.isFinite(timestamp)).sort((a, b) => a.timestamp - b.timestamp)
  const hasTrend = Number.isFinite(start) && new Set(trend.filter(({ value }) => value !== null)
    .map(row => row.timestamp)).size >= 2
  if (!hasTrend && (!Number.isFinite(kpi.baseline) || !Number.isFinite(kpi.observed))) return null

  const rows = hasTrend ? trend.map(row => ({ ...row, label: fullDate(row.date) })) : [
    { label: 'پایه', value: kpi.baseline },
    { label: 'پس از اجرا', value: kpi.observed },
  ]
  const formatter: TooltipFormatter = (params) => {
    const point = Array.isArray(params) ? params[0] : params
    const row = rows[point?.dataIndex]
    if (!row) return ''
    return tooltipContent(kpi.name, [
      { label: row.label, value: row.value === null ? null : `${impactNumber(row.value)} ${kpi.unit}`, color: style.primary },
      { label: targetLabel, value: `${impactNumber(kpi.target.threshold)} ${kpi.unit}`, color: style.target },
    ])
  }
  const reference: LineSeriesOption['markLine'] = {
    symbol: 'none',
    silent: true,
    label: { show: false },
    lineStyle: { type: 'dashed', color: style.target },
    data: [
      { name: targetLabel, yAxis: kpi.target.threshold },
      ...(hasTrend ? [{ name: startLabel, xAxis: start, lineStyle: { type: 'dotted' as const, color: style.comparison } }] : []),
    ],
  }
  const series: LineSeriesOption | BarSeriesOption = hasTrend ? {
    type: 'line',
    name: observedLabel,
    data: trend.map(({ timestamp, value }) => [timestamp, value]),
    connectNulls: false,
    symbol: 'circle',
    symbolSize: 6,
    lineStyle: { color: style.primary, width: 2 },
    itemStyle: { color: style.primary },
    markLine: reference,
  } : {
    type: 'bar',
    name: observedLabel,
    data: rows.map(({ value }) => value),
    barMaxWidth: 48,
    itemStyle: { color: style.primary },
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
      ...axisRange([...rows.map(({ value }) => value), kpi.target.threshold]),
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
        <span><i style={{ borderColor: chart.style.target }} aria-hidden="true" />{targetLabel}</span>
        {chart.hasTrend && <span><i style={{ borderColor: chart.style.comparison }} aria-hidden="true" />{startLabel}</span>}
      </div>
      <ChartHost name={`${chart.hasTrend ? 'روند' : 'مقایسهٔ قبل و بعد'} ${kpi.name}، ${kpi.unit}`} option={chart.option} />
      <details className="hm-impact-chart__data">
        <summary>داده‌های نمودار</summary>
        <table>
          <caption>{kpi.name} ({kpi.unit})</caption>
          <thead><tr><th scope="col">{chart.hasTrend ? 'تاریخ' : 'دوره'}</th><th scope="col">{observedLabel}</th></tr></thead>
          <tbody>
            {chart.rows.map(({ label, value }) => (
              <tr key={label}><th scope="row">{label}</th><td><ImpactValue value={value} /></td></tr>
            ))}
          </tbody>
        </table>
      </details>
    </div>
  )
}
