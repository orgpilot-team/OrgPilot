import { useMemo } from 'react'
import type { AnalyticalSeverity } from '../../design-system/patterns/analytical/MetricValue'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { ChartHost } from '../charts/ChartHost'
import { chartThemes } from '../charts/chart-theme'
import { axisRange } from '../charts/chart-value-axis'
import type { ChartOption } from '../charts/echarts-runtime'
import { horizontalOption, markerSeries, readingTooltip, severityColor } from './analytical-chart-option'
import './analytical-visualization.css'

export type ComparisonReading = { value: number; text: string }

type TargetComparisonProps = {
  name?: string
  unit?: string
  actual?: ComparisonReading
  target?: ComparisonReading
  baseline?: ComparisonReading
  direction: 'higher-is-better' | 'lower-is-better'
  severity?: AnalyticalSeverity
  formatAxis?: (value: number) => string
} & (
  | { evaluation: 'threshold'; warning?: ComparisonReading; critical?: ComparisonReading }
  | { evaluation: 'target-only' | 'reference' }
)

const labels = {
  actual: 'مقدار واقعی',
  target: 'هدف',
  warning: 'آستانهٔ هشدار',
  critical: 'آستانهٔ بحرانی',
  baseline: 'خط مبنا',
}

function reading(kind: keyof typeof labels, value?: ComparisonReading) {
  return value && Number.isFinite(value.value) ? { ...value, kind, label: labels[kind] } : undefined
}

function targetMarkers({ actual, target, baseline, ...props }: TargetComparisonProps) {
  return [
    reading('actual', actual),
    reading('target', target),
    reading('warning', props.evaluation === 'threshold' ? props.warning : undefined),
    reading('critical', props.evaluation === 'threshold' ? props.critical : undefined),
    reading('baseline', baseline),
  ].filter((item) => item !== undefined)
}

function targetScale(values: number[], critical: number | undefined, higher: boolean) {
  const low = Math.min(0, ...values)
  const high = Math.max(0, ...values)
  const padding = (high - low || 1) * 0.1
  if (critical === high && !higher) values.push(high + padding)
  if (critical === low && higher && low < 0) values.push(low - padding)
  return axisRange(values)
}

function thresholdRanges(min: number, max: number, higher: boolean, warning?: number, critical?: number) {
  if (warning === undefined && critical === undefined) return []
  const goodEnd = higher ? max : min
  const badEnd = higher ? min : max
  const first = higher ? Math.max(warning ?? badEnd, critical ?? badEnd) : Math.min(warning ?? badEnd, critical ?? badEnd)
  return [
    { start: goodEnd, end: first, tone: 'normal' as const },
    ...(warning === first ? [{ start: first, end: critical ?? badEnd, tone: 'warning' as const }] : []),
    ...(critical === undefined ? [] : [{ start: critical, end: badEnd, tone: 'critical' as const }]),
  ].filter(({ start, end }) => start !== end)
}

export function targetComparisonOption(props: TargetComparisonProps, theme: ThemeName): ChartOption | undefined {
  const markers = targetMarkers(props)
  const actual = markers.find(({ kind }) => kind === 'actual')
  if (!actual) return
  const higher = props.direction === 'higher-is-better'
  const critical = markers.find(({ kind }) => kind === 'critical')?.value
  const warningKind = props.evaluation === 'target-only' ? 'target' : 'warning'
  const warning = markers.find(({ kind }) => kind === warningKind)?.value
  const scale = targetScale(markers.map(({ value }) => value), critical, higher)
  const ranges = thresholdRanges(scale.min, scale.max, higher, warning, critical)
  const name = props.name ?? 'مقایسهٔ مقدار با مرجع'

  return {
    ...horizontalOption(theme, scale, props.formatAxis),
    tooltip: readingTooltip(() => ({
      title: name,
      rows: markers.map(({ label, text }) => ({ label, value: props.unit ? `${text} ${props.unit}` : text })),
    })),
    series: [
      {
        type: 'custom',
        silent: true,
        data: [scale.min],
        renderItem: (_params, api) => {
          const [left, y] = api.coord([scale.min, 0])
          const [right] = api.coord([scale.max, 0])
          return {
            type: 'group',
            children: [
              {
                type: 'rect',
                shape: { x: left, y: y - 5, width: right - left, height: 10 },
                style: { fill: chartThemes[theme].colors['border-subtle'] },
              },
              ...ranges.map(({ start, end, tone }) => {
                const [from] = api.coord([start, 0])
                const [to] = api.coord([end, 0])
                return {
                  type: 'rect' as const,
                  shape: { x: Math.min(from, to), y: y - 5, width: Math.abs(to - from), height: 10 },
                  style: { fill: severityColor(theme, tone), opacity: 0.36 },
                }
              }),
            ],
          }
        },
      },
      markerSeries([...markers.filter(({ kind }) => kind !== 'actual'), actual], theme, props.severity),
    ],
  }
}

export function TargetComparison(props: TargetComparisonProps) {
  const { theme } = useDidrahTheme()
  const option = useMemo(() => targetComparisonOption(props, theme), [props, theme])
  const markers = targetMarkers(props)
  return (
    <div className="didrah-target-comparison">
      {props.evaluation !== 'reference' && (
        <p className="didrah-target-direction">{props.direction === 'higher-is-better' ? 'بیشتر بهتر است' : 'کمتر بهتر است'}</p>
      )}
      {option
        ? <ChartHost name={props.name ?? 'مقایسهٔ مقدار با مرجع'} option={option} />
        : <p className="didrah-chart-unavailable">مقدار واقعی در دسترس نیست</p>}
      {markers.length > 0 && (
        <dl className="didrah-analytical-readings">
          {markers.map(({ kind, label, text }) => (
            <div key={kind}><dt>{label}</dt><dd><bdi>{text}</bdi>{props.unit && ` ${props.unit}`}</dd></div>
          ))}
        </dl>
      )}
    </div>
  )
}
