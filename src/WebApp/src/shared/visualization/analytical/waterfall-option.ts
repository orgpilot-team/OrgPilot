import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { chartThemes } from '../charts/chart-theme'
import { axisRange } from '../charts/chart-value-axis'
import type { ChartOption } from '../charts/echarts-runtime'
import { formatNumber, readingTooltip, splitLine } from './analytical-chart-option'

type FlowReading = { label: string; value: number | null; text: string }

/** Pass signed totals and nonnegative change magnitudes. Null means missing. */
export type FlowBalanceProps = {
  opening: FlowReading
  incoming: FlowReading
  completed: FlowReading
  otherExits: FlowReading
  closing: FlowReading
}

export type WaterfallBar = {
  label: string
  text: string
  kind: keyof FlowBalanceProps
  from: number
  to: number
}

const signs: Partial<Record<keyof FlowBalanceProps, string>> = { incoming: '+', completed: '−', otherExits: '−' }
const formatCategory = (label: string) => label.replace(/\s+(?=\S+$)/u, '\n')

export function signedFlowText(kind: keyof FlowBalanceProps, reading: FlowReading) {
  const sign = reading.value !== null && reading.value > 0 ? signs[kind] : undefined
  return `${sign ?? ''}${reading.text}`
}

export function waterfallBars(readings: FlowBalanceProps): WaterfallBar[] | undefined {
  const { opening, incoming, completed, otherExits, closing } = readings
  const values = [opening.value, incoming.value, completed.value, otherExits.value, closing.value]
  if (!values.every((value): value is number => value !== null && Number.isFinite(value))) return undefined

  const [start, added, finished, exited, end] = values
  if (added < 0 || finished < 0 || exited < 0) return undefined
  const afterIncoming = start + added
  const afterCompleted = afterIncoming - finished
  const afterExits = afterCompleted - exited
  const tolerance = Number.EPSILON * 8 * Math.max(Math.abs(start), added, finished, exited, Math.abs(end), 1)
  if (!Number.isFinite(afterIncoming) || !Number.isFinite(afterCompleted) || !Number.isFinite(afterExits) ||
      Math.abs(afterExits - end) > tolerance) return undefined

  const steps = [
    { kind: 'opening', from: 0, to: start },
    { kind: 'incoming', from: start, to: afterIncoming },
    { kind: 'completed', from: afterIncoming, to: afterCompleted },
    { kind: 'otherExits', from: afterCompleted, to: end },
    { kind: 'closing', from: 0, to: end },
  ] as const
  return steps.map((step) => ({
    ...step,
    label: readings[step.kind].label,
    text: signedFlowText(step.kind, readings[step.kind]),
  }))
}

export function waterfallOption(bars: readonly WaterfallBar[], theme: ThemeName, unit?: string): ChartOption {
  const categories = bars.map(({ label }) => label)
  const levels = bars.flatMap(({ from, to }) => [from, to])
  const low = Math.min(0, ...levels)
  const high = Math.max(0, ...levels)
  const padding = (high - low) * 0.06
  const yAxisScale = axisRange([low < 0 ? low - padding : 0, high > 0 ? high + padding : 0])
  const { colors, theme: chartTheme } = chartThemes[theme]
  const withUnit = (text: string) => unit ? `${text} ${unit}` : text
  const axisLabel = { interval: 0, margin: 8, hideOverlap: true, formatter: formatCategory }
  const labelSpace = 37

  return {
    backgroundColor: 'transparent',
    animation: false,
    grid: { left: 9, right: 39, top: 22, bottom: labelSpace, outerBoundsMode: 'same' },
    xAxis: {
      type: 'category',
      data: categories,
      inverse: true,
      axisLabel,
      axisTick: { show: false },
      axisLine: { ...chartTheme.categoryAxis.axisLine, onZero: false },
    },
    yAxis: {
      type: 'value',
      position: 'right',
      ...yAxisScale,
      axisLabel: { formatter: formatNumber, margin: 6, hideOverlap: true, showMinLabel: true, showMaxLabel: true },
      splitLine: splitLine(theme),
    },
    tooltip: readingTooltip(({ dataIndex }) => {
      const bar = bars[dataIndex]
      return bar && {
        title: bar.label,
        rows: isTotal(bar) ? [{ label: 'مقدار', value: withUnit(bar.text) }] : [
          { label: 'تغییر', value: withUnit(bar.text) },
          { label: 'مانده پیش از تغییر', value: withUnit(formatNumber(bar.from)) },
          { label: 'مانده پس از تغییر', value: withUnit(formatNumber(bar.to)) },
        ],
      }
    }),
    series: [
      {
        type: 'bar',
        stack: 'balance',
        stackStrategy: 'all',
        silent: true,
        itemStyle: { color: 'transparent', borderWidth: 0 },
        tooltip: { show: false },
        data: bars.map(({ from, to }) => Math.min(from, to)),
        markLine: {
          silent: true,
          symbol: 'none',
          label: { show: false },
          lineStyle: { color: colors['border-control'], type: [3, 2], opacity: 0.9 },
          data: bars.slice(0, -1).map(({ to }, index) => [
            { coord: [index, to] }, { coord: [index + 1, to] },
          ]),
        },
      },
      {
        type: 'bar',
        stack: 'balance',
        stackStrategy: 'all',
        barMaxWidth: 24,
        label: {
          show: true,
          position: 'top',
          distance: 4,
          color: colors['text-primary'],
          formatter: ({ dataIndex }) => `\u2066${bars[dataIndex].text}\u2069`,
        },
        data: bars.map((bar) => ({
          value: Math.abs(bar.to - bar.from),
          itemStyle: { color: colors[isTotal(bar) ? 'brand-primary' : 'text-muted'] },
          label: isTotal(bar) && bar.to < 0 ? { position: 'bottom' } : undefined,
        })),
      },
    ],
    media: [
      {
        query: { maxWidth: 359 },
        option: {
          grid: { bottom: 56 },
          xAxis: {
            axisLabel: {
              hideOverlap: false,
              formatter: (label: string, index: number) => `${index % 2 ? '\n\n' : ''}${formatCategory(label)}`,
            },
          },
        },
      },
      { option: { grid: { bottom: labelSpace }, xAxis: { axisLabel } } },
    ],
  }
}

function isTotal(bar: WaterfallBar) {
  return bar.kind === 'opening' || bar.kind === 'closing'
}
