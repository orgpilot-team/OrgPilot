import { CustomChart } from 'echarts/charts'
import type { CustomSeriesOption } from 'echarts/charts'
import type { TooltipComponentOption } from 'echarts/components'
import { use } from 'echarts/core'
import type { AnalyticalSeverity } from '../../design-system/patterns/analytical/MetricValue'
import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { chartThemes } from '../charts/chart-theme'
import { tooltipContent } from '../charts/chart-tooltip'
import type { TooltipRow } from '../charts/chart-tooltip'
import type { ChartOption } from '../charts/echarts-runtime'

use([CustomChart])

export const formatNumber = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 3 }).format
const percent = new Intl.NumberFormat('fa-IR', { style: 'percent', maximumFractionDigits: 2 })
export const formatPercent = (value: number) => percent.format(value / 100)

type ValueAxis = Extract<NonNullable<ChartOption['xAxis']>, { type?: 'value' }>
type TooltipReading = { title: string; rows: TooltipRow[] }
type Formatter = Exclude<NonNullable<TooltipComponentOption['formatter']>, string>
type TooltipPoint = Parameters<Formatter>[0]

export function readingTooltip(reading: (point: Exclude<TooltipPoint, unknown[]>) => TooltipReading | undefined): TooltipComponentOption {
  return {
    trigger: 'item',
    renderMode: 'html',
    confine: true,
    transitionDuration: 0,
    appendTo: (canvas) => canvas.parentElement,
    formatter: (points) => {
      const point = Array.isArray(points) ? points[0] : points
      const data = point && reading(point)
      return data ? tooltipContent(data.title, data.rows) : ''
    },
  }
}

export function splitLine(theme: ThemeName) {
  return {
    lineStyle: {
      ...chartThemes[theme].theme.valueAxis.splitLine.lineStyle,
      width: 0.75,
      opacity: theme === 'dark' ? 0.72 : 0.85,
      type: theme === 'dark' ? [4, 3] : 'dashed' as const,
    },
  }
}

export function horizontalOption(
  theme: ThemeName,
  scale: { min: number; max: number; interval?: number },
  formatter = formatNumber,
  categories = [''],
): ChartOption {
  return {
    animation: false,
    backgroundColor: 'transparent',
    grid: { top: 5, right: 12, bottom: 23, left: 12, outerBoundsMode: 'same' },
    xAxis: {
      type: 'value',
      ...scale,
      splitNumber: 4,
      inverse: false,
      axisLabel: { formatter, margin: 7, hideOverlap: true, showMinLabel: true, showMaxLabel: true },
      axisTick: { show: false },
      axisLine: { ...chartThemes[theme].theme.categoryAxis.axisLine, onZero: false },
      splitLine: splitLine(theme),
    } satisfies ValueAxis,
    yAxis: { type: 'category', data: categories.map((_, index) => String(index)), inverse: true, show: false },
  }
}

export function severityColor(theme: ThemeName, severity?: AnalyticalSeverity) {
  const { colors } = chartThemes[theme]
  switch (severity) {
    case 'normal': return colors['status-success']
    case 'warning': return colors['status-warning']
    case 'critical': return colors['status-critical']
    default: return colors['brand-primary']
  }
}

type Marker = { kind: 'actual' | 'target' | 'warning' | 'critical' | 'baseline'; value: number }

export function markerSeries(markers: readonly Marker[], theme: ThemeName, severity?: AnalyticalSeverity): CustomSeriesOption {
  const { colors } = chartThemes[theme]
  return {
    type: 'custom',
    z: 5,
    data: markers.map(({ value }) => [value, 0]),
    renderItem: ({ dataIndex }, api) => {
      const { kind, value } = markers[dataIndex]
      const [x, y] = api.coord([value, 0])
      if (kind === 'actual') {
        return {
          type: 'polygon',
          shape: { points: [[x, y - 7], [x + 7, y], [x, y + 7], [x - 7, y]] },
          style: { fill: severityColor(theme, severity), stroke: colors['surface-input'], lineWidth: 1.5 },
        }
      }

      const top = kind === 'warning' ? y : y - 12
      const bottom = kind === 'critical' ? y : y + 12
      return {
        type: 'group',
        children: [
          // Use a wider hit area than the visible line.
          { type: 'rect', shape: { x: x - 3, y: top, width: 6, height: bottom - top }, style: { fill: 'transparent' } },
          {
            type: 'line',
            shape: { x1: x, y1: top, x2: x, y2: bottom },
            style: {
              stroke: colors['text-secondary'],
              lineWidth: kind === 'target' ? 2 : 1,
              lineDash: kind === 'baseline' ? [3, 2] : undefined,
            },
          },
        ],
      }
    },
  }
}
