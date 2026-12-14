import type { LineSeriesOption } from 'echarts/charts'
import type { TooltipComponentOption } from 'echarts/components'
import type { ReactNode } from 'react'
import { useMemo } from 'react'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { chartThemes } from './chart-theme'
import type { ChartOption } from './echarts-runtime'
import { LineChart } from './LineChart'
import { lineChartColors } from './line-chart-option'
import type { TrendValues } from './line-chart-option'
import { trendAnomalyPoints } from './SalesChartMotion'
import { axisRange, chartValue, missing, SalesChartPanel, SalesChartState, tooltipContent } from './SalesChartPresentation'
import type { SalesChartPresentation, SalesChartValueAxis, TrendObservation } from './SalesChartPresentation'

export type { TrendObservation } from './SalesChartPresentation'

export type SalesTrendChartProps = Omit<SalesChartPresentation, 'variant'> & {
  /** Supply null while loading. Supply an empty array when there are no observations. */
  data: readonly TrendObservation[] | null
  currentLabel?: string
  previousLabel?: string
  note?: ReactNode
  compact?: boolean
}

type TooltipFormatter = Exclude<NonNullable<TooltipComponentOption['formatter']>, string>
const emptyTrend: readonly TrendObservation[] = []

const trendTooltip = (observations: readonly TrendObservation[], unit: string, theme: ThemeName): TooltipFormatter => (params) => {
  const points = Array.isArray(params) ? params : [params]
  const index = points[0]?.dataIndex
  const row = observations[index]
  if (!row) return ''

  const colors = lineChartColors(theme)
  const rows = points.flatMap(({ seriesId, seriesName }) => seriesId === 'current' || seriesId === 'previous'
    ? [{ label: seriesName ?? '', value: row[seriesId], color: colors[seriesId] }]
    : [])
  if (!rows.length) return ''
  return tooltipContent(`${row.day} · ${unit}`, rows)
}

function createTrendOption(
  name: ThemeName,
  sales: readonly TrendObservation[],
  values: TrendValues,
  trendRange: SalesChartValueAxis,
  currentName: string,
  previousName: string | null,
  unit: string,
  compact: boolean,
  events: ReturnType<typeof trendAnomalyPoints>,
): ChartOption {
  const theme = chartThemes[name]
  const series: LineSeriesOption[] = [{
    id: 'current', name: currentName, type: 'line', data: values.current,
    markPoint: {
      silent: true,
      symbol: 'diamond',
      symbolSize: 13,
      label: { show: true, position: 'bottom', distance: 6, color: theme.anomaly, formatter: '{b}' },
      itemStyle: { color: theme.anomaly, borderWidth: 2, borderColor: theme.plot },
      data: events,
    },
  }]
  if (previousName !== null) series.push({ id: 'previous', name: previousName, type: 'line', data: values.previous })
  return {
    grid: compact ? { top: 14, bottom: previousName === null ? 28 : 64, left: 25, right: 40 }
      : { top: 60, bottom: 38, left: 26, right: 42 },
    legend: previousName === null ? { show: false } : {
      ...(compact ? { bottom: 8, right: 30 } : { top: 14, right: 22 }),
      icon: 'circle',
      itemWidth: 10,
      itemHeight: 10,
      itemGap: 18,
      data: [previousName, currentName],
      align: 'right',
    },
    tooltip: { formatter: trendTooltip(sales, unit, name) },
    xAxis: {
      type: 'category',
      inverse: true,
      boundaryGap: false,
      data: sales.map(({ day }) => day),
      axisLabel: { hideOverlap: true, margin: 12 },
    },
    yAxis: { type: 'value', position: 'right', ...trendRange },
    series,
  }
}

function SalesValues({ observations, currentName, previousName, unit }: {
  observations: readonly TrendObservation[]
  currentName: string
  previousName: string
  unit: string
}) {
  return (
    <details className="didrah-sales-chart-table didrah-scrollbar">
      <summary>مقادیر نمودار روند فروش</summary>
      <table>
        <caption>فروش خالص روزانه به {unit}</caption>
        <thead><tr><th scope="col">روز</th><th scope="col">{currentName}</th><th scope="col">{previousName}</th></tr></thead>
        <tbody>
          {observations.map(({ id, day, current, previous, anomaly }) => (
            <tr key={id}>
              <th scope="row">{day}{anomaly && <small>{anomaly}</small>}</th>
              <td>{current === null ? missing : <bdi dir="ltr">{current}</bdi>}</td>
              <td>{previous === null ? missing : <bdi dir="ltr">{previous}</bdi>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </details>
  )
}

type SalesTrendPlotProps = Pick<SalesTrendChartProps, 'data' | 'unit' | 'animation' | 'valueAxis' | 'compact'> & {
  accessibleName: string
  currentLabel: string
  previousLabel: string | null
  emptyState?: ReactNode
}

export function SalesTrendPlot({ data, unit, accessibleName, compact = false, animation, valueAxis,
  currentLabel, previousLabel, emptyState }: SalesTrendPlotProps) {
  const { theme } = useDidrahTheme()
  const observations = data ?? emptyTrend
  const compactLayout = compact && theme === 'dark'
  const mapped = useMemo(() => {
    const values = {
      current: observations.map(({ current }) => chartValue(current)),
      previous: observations.map(({ previous }) => previousLabel === null ? null : chartValue(previous)),
    }
    const range = valueAxis ?? axisRange([...values.current, ...values.previous])
    const events = trendAnomalyPoints(observations, values.current)
    const option = createTrendOption(theme, observations, values, range, currentLabel, previousLabel, unit, compactLayout, events)
    return {
      option,
      accepted: values,
      events,
      identity: JSON.stringify(observations.map(({ id, day, current, previous, anomaly }) => [id, day, current, previous, anomaly])),
      structure: JSON.stringify([range, unit, currentLabel, previousLabel, observations.map(({ id, day, anomaly }, index) =>
        [id, day, anomaly, values.current[index] === null, values.previous[index] === null],
      )]),
      hasValues: [...values.current, ...values.previous].some((value) => value !== null),
    }
  }, [observations, theme, compactLayout, valueAxis, currentLabel, previousLabel, unit])
  const { hasValues, ...chart } = mapped
  return hasValues ? <LineChart name={accessibleName} animation={animation} revealDirection="right-to-left" {...chart} /> : emptyState
}

export function SalesTrendChart({
  data, title, description, unit, accessibleName = title, regionLabel, className,
  compact = false, animation, valueAxis, note,
  currentLabel = 'دورهٔ جاری', previousLabel = 'دورهٔ قبل',
}: SalesTrendChartProps) {
  const observations = data ?? emptyTrend
  const panelClass = [className, compact && 'didrah-line-chart-compact'].filter(Boolean).join(' ')
  const chartNote = note ?? (observations.some(({ anomaly }) => anomaly)
    ? 'نشان لوزی، رویداد ثبت‌شده را نشان می‌دهد.'
    : null)

  return (
    <SalesChartPanel title={title} description={description} className={panelClass} regionLabel={regionLabel}>
      <SalesTrendPlot data={data} unit={unit} accessibleName={accessibleName} compact={compact} animation={animation}
        valueAxis={valueAxis} currentLabel={currentLabel} previousLabel={previousLabel} emptyState={
          <SalesChartState loading={data === null} loadingTitle="در حال دریافت داده‌های فروش" emptyTitle="داده‌ای برای روند فروش وجود ندارد" />
        } />
      {data !== null && (
        <>
          {chartNote && <p className="didrah-sales-chart-note">{chartNote}</p>}
          <SalesValues observations={observations} currentName={currentLabel} previousName={previousLabel} unit={unit} />
        </>
      )}
    </SalesChartPanel>
  )
}
