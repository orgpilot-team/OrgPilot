import { use } from 'echarts/core'
import { PieChart } from 'echarts/charts'
import type { BarSeriesOption, CustomSeriesOption, LineSeriesOption, PieSeriesOption } from 'echarts/charts'
import type { TooltipComponentOption } from 'echarts/components'
import { Button, Tooltip } from 'antd'
import { useMemo, useState } from 'react'
import type { ChartCategory, ChartPoint, ChartSeries, ChartSpec, ChartUnavailable } from '../../api/account-contract'
import { exactChartValue } from '../../api/presentation-validation'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { ChartHost } from './ChartHost'
import { chartThemes, luminousChartAxisLabel } from './chart-theme'
import { tooltipContent } from './chart-tooltip'
import { axisRange, lineAxisRanges } from './chart-value-axis'
import type { SalesChartValueAxis } from './chart-value-axis'
import { LineChart } from './LineChart'
import { trendSeriesColor } from './line-chart-option'
import type { TrendLineAppearance, TrendRevealDirection } from './line-chart-option'
import { luminousColumn } from './luminous-branch-sales'
import { missing } from './SalesChartPresentation'
import type { ChartOption } from './echarts-runtime'
import './product-charts.css'

use([PieChart])
const canPlot = (chart: ChartSpec) => chart.series.every(({ points }) =>
  points.every(({ value }) => value === null || exactChartValue(value) !== null))

function ExactPlotUnavailable() {
  return <p role="status">نمایش دقیق نمودار ممکن نیست. مقدارهای دقیق در جدول داده‌ها آمده‌اند.</p>
}

function ProductChart({ chart, requireExactPlot, formatCategory }: {
  chart: ChartSpec; requireExactPlot: boolean; formatCategory?: ProductChartFormat['formatCategory']
}) {
  const format = { formatCategory }
  const series: (BarSeriesOption|PieSeriesOption)[]=chart.type==='donut' ?
    [{type:'pie',radius:['42%','70%'],data:chart.categories.map((cat,i)=>({name:categoryText(cat, format),value:exactChartValue(chart.series[0].points[i].value)!}))}]
    : chart.series.map((s) => ({ type: 'bar', stack: 'total', name: s.labelFa, data: s.points.map(p => exactChartValue(p.value)) }))
  const formatter: TooltipFormatter = (params) => {
    const index = (Array.isArray(params) ? params[0] : params)?.dataIndex
    const category = chart.categories[index]
    if (!category) return ''
    const rows = chart.series.map((entry) => ({ label: entry.labelFa, value: pointText(entry.points[index]) }))
    if (requireExactPlot && chart.targetLine) rows.push({ label: chart.targetLine.labelFa,
      value: chart.targetLine.displayText ?? chart.targetLine.value })
    return tooltipContent(`${categoryText(category, format)} · ${chart.unit}`, rows)
  }
  if (requireExactPlot && chart.type !== 'donut' && chart.targetLine &&
      exactChartValue(chart.targetLine.value) !== null && series[0]?.type === 'bar') {
    series[0].markLine = { symbol: 'none', data: [{ name: chart.targetLine.labelFa,
      yAxis: exactChartValue(chart.targetLine.value)!, label: { formatter: chart.targetLine.displayText ?? chart.targetLine.value } }] }
  }
  const option:ChartOption={
    animation:false,tooltip:{trigger:chart.type==='donut'?'item':'axis',renderMode:'html',confine:true,formatter},
    legend:{show:chart.series.length>1||chart.type==='donut'},
    ...(chart.type==='donut'?{}:{grid:{left:12,right:16,top:36,bottom:22,outerBoundsMode:'same' as const},
      xAxis:{type:'category' as const,data:chart.categories.map(c=>categoryText(c, format)),axisLabel:{hideOverlap:true}},
      yAxis:{type:'value' as const,name:chart.unit}}),series,
  }
  return <section className="didrah-assistant-analysis-chart didrah-product-chart" aria-label={chart.titleFa}>
    <ProductChartTitle title={chart.titleFa} />
    {canPlot(chart) && (!requireExactPlot || !chart.targetLine || exactChartValue(chart.targetLine.value) !== null) ? <ChartHost name={chart.titleFa} option={option} deferUntilVisible /> : <ExactPlotUnavailable />}
    <details className="didrah-product-chart-evidence didrah-scrollbar"><summary>داده‌ها و شواهد نمودار</summary>
      <table><caption>{chart.titleFa} · {chart.unit}</caption>
        <thead><tr><th scope="col">دسته</th>{chart.series.map(s=><th scope="col" key={s.id}>{s.labelFa}</th>)}</tr></thead>
        <tbody>{chart.categories.map((c,i)=><tr key={c.id}><th scope="row">{categoryText(c, format)}</th>
          {chart.series.map(s=><td key={s.id}><bdi>{s.points[i].value??'ثبت نشده'}</bdi>
            <small> · <bdi>{s.points[i].lineage.queryId}</bdi></small></td>)}</tr>)}</tbody>
      </table>
      {requireExactPlot && <ProductChartReferenceEvidence chart={chart} />}
      <p>نسخهٔ داده: <bdi>{chart.snapshotId}</bdi></p>
    </details>
  </section>
}

type ProductChartFormat = {
  formatCategory?: (category: ChartCategory) => string
  formatPointDate?: (point: ChartPoint, series: ChartSeries, category: ChartCategory) => string | null
  categoryAxis?: TrendRevealDirection
  revealDirection?: TrendRevealDirection
  references?: readonly ProductChartReference[]
  showTitle?: boolean
  missedCategories?: readonly string[]
  showEvidence?: boolean
}

export type ProductChartReference = {
  kind: 'target' | 'warning' | 'critical' | 'baseline'
  date: string
  validity?: { from: string; through: string }
  value: string
  unit: string
  labelFa?: string
  sourceQueryId?: string
  evidenceRef?: string
  definitionId?: string
  snapshotId?: string
}

export type ProductChartPresentation = ProductChartFormat & (
  | { kind: 'luminous-column' }
  | ({ kind: 'luminous-line' } & TrendLineAppearance)
)

const persianDigits = '۰۱۲۳۴۵۶۷۸۹'
export const exactPersian = (value: string) => value.replace(/[0-9]/g, (digit) => persianDigits[Number(digit)]).replace('.', '٫')
const axisFormatter = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 5 })
const seriesId = (id: string) => `reading-${id}`

function pointText(point: ChartPoint) {
  return point.value === null ? null : point.displayText ?? exactPersian(point.value)
}

function categoryText(category: ChartCategory, format: ProductChartFormat) {
  return format.formatCategory?.(category) ?? category.labelFa
}

const referenceStyle = {
  target: { label: 'هدف', stroke: 'dashed', color: 'status-success' },
  warning: { label: 'آستانهٔ هشدار', stroke: 'dashed', color: 'status-warning' },
  critical: { label: 'آستانهٔ بحرانی', stroke: 'dashed', color: 'status-critical' },
  baseline: { label: 'خط مبنا', stroke: 'dotted', color: 'text-secondary' },
} as const
const referenceWeight = { width: 1.25, opacity: .75 }

const referenceScope = (reference: ProductChartReference) => reference.validity ? 'بازهٔ اعتبار' : 'فقط تاریخ قطع داده'
const referenceLabel = (reference: ProductChartReference) =>
  `${reference.labelFa ?? referenceStyle[reference.kind].label} · ${referenceScope(reference)}`

function datedReferences(chart: ChartSpec, references: readonly ProductChartReference[] = []) {
  return references.flatMap(reference => {
    if (reference.unit !== chart.unit) return []
    const indexes = chart.categories.flatMap(({ id }, index) => {
      const active = reference.validity ? id >= reference.validity.from && id <= reference.validity.through : id === reference.date
      return active ? [index] : []
    })
    return indexes.length ? [{ reference, indexes, numeric: exactChartValue(reference.value) }] : []
  })
}

type TooltipFormatter = Exclude<NonNullable<TooltipComponentOption['formatter']>, string>

type LegendItem = { label: string; color: string; stroke?: 'dashed' | 'dotted' }

export function ChartLegend({ items }: { items: readonly LegendItem[] }) {
  return <ul className="didrah-chart-legend" aria-label="راهنمای نمودار">
    {items.map(({ label, color, stroke }, index) => <li key={index}>
      <span style={{ borderColor: color, borderBlockStartStyle: stroke }} aria-hidden="true" />
      {label}
    </li>)}
  </ul>
}

function ProductChartTitle({ title }: { title: string }) {
  return <Tooltip title={title} trigger={['hover', 'focus']}>
    <h3 className="didrah-product-chart-title" tabIndex={0}>{title}</h3>
  </Tooltip>
}

export function createProductChartOption(chart: ChartSpec, theme: ThemeName, presentation: ProductChartPresentation,
  valueAxis?: SalesChartValueAxis): ChartOption {
  const column = presentation.kind === 'luminous-column'
  const style = chartThemes[theme]
  const labels = chart.categories.map((category) => categoryText(category, presentation))
  const values = chart.series.map(({ points }) => points.map(({ value }) => exactChartValue(value)))
  const target = chart.targetLine && exactChartValue(chart.targetLine.value)
  const dated = datedReferences(chart, presentation.references)
  const references = dated.flatMap(({ numeric, ...entry }) => numeric === null ? [] : [{ ...entry, numeric }])
  const comparison = chart.series.length > 1
  const compactArea = theme === 'dark' && presentation.kind === 'luminous-line' && presentation.fill === 'area' && !comparison
  const formatter: TooltipFormatter = (params) => {
    const entries = Array.isArray(params) ? params : [params]
    const index = entries[0]?.dataIndex
    const category = chart.categories[index]
    if (!category) return ''
    const rows = chart.series.map((series, position) => {
      const point = series.points[index]
      const date = presentation.formatPointDate?.(point, series, category)
      return { label: date ? `${series.labelFa} · ${date}` : series.labelFa, value: pointText(point), color: trendSeriesColor(theme, position) }
    })
    for (const { reference } of dated.filter(({ indexes }) => indexes.includes(index))) {
      rows.push({ label: referenceLabel(reference), value: `${exactPersian(reference.value)} ${reference.unit}`,
        color: style.colors[referenceStyle[reference.kind].color] })
    }
    if (chart.targetLine) rows.push({
      label: chart.targetLine.labelFa, value: `${exactPersian(chart.targetLine.value)} ${chart.targetLine.unit}`,
      color: style.colors[referenceStyle.target.color],
    })
    return tooltipContent(`${labels[index]} · ${chart.unit}`, rows)
  }
  const series: (BarSeriesOption | LineSeriesOption | CustomSeriesOption)[] = chart.series.map((entry, position) => {
    const common = { id: seriesId(entry.id), name: entry.labelFa }
    const color = trendSeriesColor(theme, position)
    if (column) return { ...luminousColumn(values[position], theme, color, position > 0), ...common }
    return {
      ...common,
      type: 'line',
      data: values[position],
      ...(position === 0 && presentation.missedCategories?.length ? {
        markPoint: {
          silent: true, symbol: 'circle', symbolSize: 9, label: { show: false },
          itemStyle: { color: style.colors['status-warning'] },
          data: entry.points.flatMap((point, index) => presentation.missedCategories?.includes(point.categoryId)
            && values[position][index] !== null ? [{ name: "خارج از هدف", coord: [index, values[position][index]!] as [number, number] }] : []),
        },
      } : {}),
      connectNulls: false,
      step: presentation.interpolation === 'step' ? 'end' : false,
      smooth: presentation.interpolation === 'monotone',
      smoothMonotone: presentation.interpolation === 'monotone' ? 'x' : undefined,
      areaStyle: presentation.fill === 'area' ? { opacity: .18 } : undefined,
    }
  })
  if (chart.targetLine && target !== null) {
    series.push({
      type: 'line', silent: true, tooltip: { trigger: 'none' }, z: 1,
      markLine: {
        silent: true, animation: false, symbol: 'none',
        lineStyle: { color: style.colors[referenceStyle.target.color], type: 'dashed', ...referenceWeight },
        label: { show: false },
        data: [{ yAxis: target }],
      },
    })
  }
  if (references.length) {
    series.push({
      type: 'custom', id: 'reference-lines', silent: true, tooltip: { show: false, trigger: 'none' }, z: 1,
      data: references.map((_, index) => index),
      encode: { x: -1, y: -1, tooltip: [] },
      renderItem: ({ coordSys, dataIndex }, api) => {
        if (coordSys.type !== 'cartesian2d') return
        const { x, width } = coordSys as typeof coordSys & { x: number; width: number }
        const { reference, indexes, numeric } = references[dataIndex]
        const [start, y] = api.coord([indexes[0], numeric])
        const [end] = api.coord([indexes[indexes.length - 1], numeric])
        const spacing = width / Math.max(1, labels.length - Number(!column))
        // A cutoff guide occupies part of one category. An explicit validity interval spans its categories.
        const margin = spacing * (reference.validity ? .5 : .34)
        const { color, stroke } = referenceStyle[reference.kind]
        return {
          type: 'line', z2: 4, silent: true,
          shape: { x1: Math.max(x, Math.min(start, end) - margin), x2: Math.min(x + width, Math.max(start, end) + margin), y1: y, y2: y },
          style: { stroke: style.colors[color], lineDash: stroke === 'dotted' ? [1, 3] : [5, 4],
            lineWidth: referenceWeight.width, opacity: referenceWeight.opacity },
        }
      },
    })
  }
  return {
    animation: false,
    backgroundColor: 'transparent',
    tooltip: { trigger: 'axis', renderMode: 'html', confine: true, transitionDuration: 0, formatter },
    grid: compactArea ? { top: 14, bottom: 28, left: 25, right: 40 }
      : { top: 20, bottom: 28, left: 21, right: 62 },
    xAxis: {
      type: 'category', data: chart.categories.map(({ id }) => id), boundaryGap: column,
      inverse: presentation.categoryAxis === 'right-to-left',
      axisLabel: {
        formatter: (_id: string, index: number) => labels[index], interval: Math.max(0, Math.ceil((labels.length - 1) / 9) - 1),
        hideOverlap: true, showMinLabel: true, showMaxLabel: true, margin: compactArea ? 12 : 9,
      },
    },
    yAxis: {
      type: 'value', position: 'right', ...(!column && valueAxis ? valueAxis :
        axisRange([...values.flat(), target ?? null, ...references.map(({ numeric }) => numeric)])),
      axisLabel: { formatter: (value: number) => axisFormatter.format(value) },
      ...(column && theme === 'dark' ? {
        axisLabel: { color: luminousChartAxisLabel, formatter: (value: number) => axisFormatter.format(value) },
        splitLine: { lineStyle: { color: '#577bb34b', type: [3, 3], width: 1 } },
      } : {}),
    },
    series,
  }
}

export function ProductChartReferenceEvidence({ chart, references, formatDate }: {
  chart: ChartSpec
  references?: readonly ProductChartReference[]
  formatDate?: (date: string) => string
}) {
  const dated = datedReferences(chart, references)
  const dateLabel = (date: string) => formatDate?.(date) ?? chart.categories.find(({ id }) => id === date)?.labelFa ?? date
  return <>
    {chart.targetLine && <p>{chart.targetLine.labelFa} · <bdi dir="ltr">{exactPersian(chart.targetLine.value)}</bdi>
      {' '}{chart.targetLine.unit} · <bdi>{chart.targetLine.lineage.queryId}</bdi> · <bdi>{chart.targetLine.lineage.evidenceRef}</bdi></p>}
    {dated.length > 0 && <table><caption>شواهد مقادیر مرجع</caption>
      <thead><tr><th scope="col">مرجع</th><th scope="col">تاریخ</th><th scope="col">مقدار</th><th scope="col">شواهد</th></tr></thead>
      <tbody>{dated.map(({ reference }, index) => <tr key={index}>
        <th scope="row">{referenceLabel(reference)}</th>
        <td>{dateLabel(reference.date)}
          {reference.validity && <small> · {dateLabel(reference.validity.from)} تا {dateLabel(reference.validity.through)}</small>}</td>
        <td><bdi dir="ltr">{exactPersian(reference.value)}</bdi> {reference.unit}</td>
        <td>{[reference.sourceQueryId, reference.evidenceRef, reference.definitionId, reference.snapshotId].filter(Boolean).map((id, i) =>
          <bdi key={i}>{i > 0 && ' · '}{id}</bdi>)}</td>
      </tr>)}</tbody>
    </table>}
  </>
}

function ProductLuminousChart({ chart, presentation, requireExactPlot = false, adaptiveLineAxis = false }: {
  chart: ChartSpec; presentation: ProductChartPresentation; requireExactPlot?: boolean; adaptiveLineAxis?: boolean
}) {
  const { theme } = useDidrahTheme()
  const [focused, setFocused] = useState(true)
  const ranges = useMemo(() => {
    if (!adaptiveLineAxis || presentation.kind !== 'luminous-line') return null
    const values = chart.series.flatMap(({ points }) => points.map(({ value }) => exactChartValue(value)))
    const target = chart.targetLine ? exactChartValue(chart.targetLine.value) : null
    const references = datedReferences(chart, presentation.references).map(({ numeric }) => numeric)
    return lineAxisRanges([...values, target, ...references], chart.unit)
  }, [adaptiveLineAxis, chart, presentation])
  const range = ranges ? (focused ? ranges.focused : ranges.full) : undefined
  const canFocus = ranges !== null && ranges.focused !== ranges.full
  const option = useMemo(() => createProductChartOption(chart, theme, presentation, range),
    [chart, theme, presentation, range])
  const { references } = presentation
  const legend: LegendItem[] = chart.series.map(({ labelFa }, index) => ({
    label: labelFa, color: trendSeriesColor(theme, index),
    stroke: presentation.kind === 'luminous-line' && theme === 'light' && index > 0 ? 'dashed' : undefined,
  }))
  const referenceKeys = new Map<string, LegendItem>()
  for (const { reference, numeric } of datedReferences(chart, references)) {
    if (numeric === null) continue
    const { color, stroke } = referenceStyle[reference.kind]
    referenceKeys.set(`${reference.kind}-${referenceScope(reference)}`, {
      label: `${referenceStyle[reference.kind].label} · ${referenceScope(reference)}`, color: chartThemes[theme].colors[color], stroke,
    })
  }
  if (chart.targetLine && exactChartValue(chart.targetLine.value) !== null) legend.push({
    label: chart.targetLine.labelFa, color: chartThemes[theme].colors[referenceStyle.target.color], stroke: 'dashed',
  })
  if (presentation.missedCategories?.length) legend.push({
    label: 'خارج از هدف', color: chartThemes[theme].colors['status-warning'],
  })
  legend.push(...referenceKeys.values())
  const trend = useMemo(() => ({
    accepted: Object.fromEntries(chart.series.map(({ id, points }) => [seriesId(id), points.map(({ value }) => exactChartValue(value))])),
    identity: JSON.stringify([chart, references]),
    structure: JSON.stringify([option.yAxis, presentation.kind, presentation.categoryAxis,
      presentation.kind === 'luminous-line' ? [presentation.fill, presentation.interpolation] : null,
      chart.unit, chart.targetLine, references?.map(({ date, validity, kind }) => [date, validity, kind]),
      chart.categories, chart.series.map(({ id, labelFa, points }) =>
        [id, labelFa, points.map(({ value }) => value === null)])]),
  }), [chart, option.yAxis, presentation, references])

  const plottable = canPlot(chart) && (!requireExactPlot || !chart.targetLine || exactChartValue(chart.targetLine.value) !== null)
  return <section className="didrah-product-chart didrah-product-chart-luminous" aria-label={chart.titleFa}>
    {presentation.showTitle !== false && <ProductChartTitle title={chart.titleFa} />}
    <p className="didrah-product-chart-unit">{chart.unit}</p>
    {plottable && range && <div className="didrah-product-chart-scale">
      <span>مقیاس {canFocus && focused ? 'متمرکز' : 'کامل'} محور عمودی: <bdi>{axisFormatter.format(range.min)}</bdi>
        {' تا '}<bdi>{axisFormatter.format(range.max)}</bdi> {chart.unit}</span>
      {canFocus && <Button size="small" onClick={() => setFocused(current => !current)}>
        {focused ? 'مقیاس کامل' : 'مقیاس متمرکز'}
      </Button>}
    </div>}
    {!plottable ? <ExactPlotUnavailable /> : presentation.kind === 'luminous-line'
      ? <LineChart name={chart.titleFa} option={option} {...trend} appearance={presentation}
        revealDirection={presentation.revealDirection ?? 'left-to-right'} deferUntilVisible />
      : <ChartHost name={chart.titleFa} option={option} deferUntilVisible />}
    {plottable && <ChartLegend items={legend} />}
    {presentation.showEvidence !== false && <details className="didrah-product-chart-evidence didrah-scrollbar"><summary>داده‌ها و شواهد نمودار</summary>
      <table><caption>{chart.titleFa} · {chart.unit}</caption>
        <thead><tr><th scope="col">دسته</th>{chart.series.map(({ id, labelFa }) => <th key={id} scope="col">{labelFa}</th>)}</tr></thead>
        <tbody>{chart.categories.map((category, index) => <tr key={category.id}><th scope="row">{categoryText(category, presentation)}</th>
          {chart.series.map((series) => {
            const point = series.points[index]
            const value = point.value === null ? null : exactPersian(point.value)
            const date = presentation.formatPointDate?.(point, series, category)
            return <td key={series.id}>{date && <small>{date} · </small>}{value === null ? missing : <bdi dir="ltr">{value}</bdi>}
              <small> · <bdi>{point.lineage.queryId}</bdi></small></td>
          })}</tr>)}</tbody>
      </table>
      <ProductChartReferenceEvidence chart={chart} references={references} />
      <p>نسخهٔ داده · <bdi>{chart.snapshotId}</bdi></p>
    </details>}
  </section>
}

export function ProductCharts({ charts, unavailable, presentation, requireExactPlot = false, formatCategory,
  adaptiveLineAxis = false }: {
  charts: readonly ChartSpec[]; unavailable: readonly ChartUnavailable[]; presentation?: ProductChartPresentation
  requireExactPlot?: boolean; formatCategory?: ProductChartFormat['formatCategory']; adaptiveLineAxis?: boolean
}) {
  const format = <T extends ProductChartPresentation>(value: T): T =>
    formatCategory ? { ...value, formatCategory } : value
  return <>{charts.map(chart => {
    if (chart.type === 'line') return <ProductLuminousChart key={chart.chartId} chart={chart} requireExactPlot={requireExactPlot}
      adaptiveLineAxis={adaptiveLineAxis} presentation={format(presentation?.kind === 'luminous-line' ? presentation : defaultLine)} />
    if (chart.type === 'bar' || chart.type === 'grouped_bar') return <ProductLuminousChart key={chart.chartId} chart={chart} requireExactPlot={requireExactPlot}
      presentation={format(presentation?.kind === 'luminous-column' ? presentation : defaultColumn)} />
    return <ProductChart key={chart.chartId} chart={chart} requireExactPlot={requireExactPlot}
      formatCategory={formatCategory ?? presentation?.formatCategory} />
  })}
    {unavailable.map(chart=><p role="status" key={chart.chartId}>{chart.messageFa}</p>)}</>
}

const defaultLine = { kind: 'luminous-line', fill: 'none', interpolation: 'linear' } as const
const defaultColumn = { kind: 'luminous-column' } as const
