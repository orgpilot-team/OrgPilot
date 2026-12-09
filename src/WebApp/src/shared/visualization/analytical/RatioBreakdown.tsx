import { useMemo } from 'react'
import type { AnalyticalSeverity } from '../../design-system/patterns/analytical/MetricValue'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { ChartHost } from '../charts/ChartHost'
import { chartThemes } from '../charts/chart-theme'
import type { ChartOption } from '../charts/echarts-runtime'
import { formatPercent, horizontalOption, markerSeries, readingTooltip } from './analytical-chart-option'
import type { ComparisonReading } from './TargetComparison'
import './analytical-visualization.css'

type RatioReading = { label: string; value: number | null; text: string }

type RatioBreakdownProps = {
  name?: string
  numerator: RatioReading
  denominator: RatioReading
  remainder?: RatioReading
  actualPercent?: ComparisonReading | null
  targetPercent?: ComparisonReading
  severity?: AnalyticalSeverity
}

function isPercent(value: number) {
  return value >= 0 && value <= 100
}

function ratioReadings({ numerator, denominator, remainder, actualPercent, targetPercent }: RatioBreakdownProps) {
  const { value: part } = numerator
  const { value: total } = denominator
  const canPlot = part !== null && total !== null && Number.isFinite(part) && Number.isFinite(total)
    && total > 0 && part >= 0 && part <= total && (!remainder || remainder.value === total - part)
  const share = canPlot ? part / total * 100 : undefined
  const actual = actualPercent === undefined && share !== undefined
    ? { value: share, text: formatPercent(share) } : actualPercent
  return {
    share,
    actual: actual && isPercent(actual.value) ? actual : undefined,
    target: targetPercent && isPercent(targetPercent.value) ? targetPercent : undefined,
    population: remainder ? [numerator, remainder, denominator] : [numerator, denominator],
  }
}

export function ratioBreakdownOption(props: RatioBreakdownProps, theme: ThemeName): ChartOption | undefined {
  const { share, actual, target, population } = ratioReadings(props)
  if (share === undefined) return
  const { colors } = chartThemes[theme]
  const markers = [
    ...(target ? [{ kind: 'target' as const, value: target.value }] : []),
    ...(actual ? [{ kind: 'actual' as const, value: actual.value }] : []),
  ]
  return {
    ...horizontalOption(theme, { min: 0, max: 100, interval: 25 }, formatPercent),
    tooltip: readingTooltip(() => ({
      title: props.name ?? 'ترکیب جمعیت و نسبت',
      rows: [
        ...population.map(({ label, text }) => ({ label, value: text })),
        ...(actual ? [{ label: 'نسبت واقعی', value: actual.text }] : []),
        ...(target ? [{ label: 'هدف', value: target.text }] : []),
      ],
    })),
    series: [
      {
        type: 'bar', stack: 'population', barWidth: 12, data: [share],
        showBackground: !props.remainder, backgroundStyle: { color: colors['border-subtle'] },
        itemStyle: { color: colors['brand-primary'] },
      },
      ...(props.remainder ? [{
        type: 'bar' as const, stack: 'population', data: [100 - share],
        itemStyle: { color: colors['text-muted'], opacity: 0.6 },
      }] : []),
      markerSeries(markers, theme, props.severity),
    ],
  }
}

export function RatioBreakdown(props: RatioBreakdownProps) {
  const { theme } = useDidrahTheme()
  const option = useMemo(() => ratioBreakdownOption(props, theme), [props, theme])
  const { actual, target, population } = ratioReadings(props)
  return (
    <div className="didrah-ratio-breakdown">
      {option
        ? <ChartHost name={props.name ?? 'ترکیب جمعیت و نسبت'} option={option} />
        : <p className="didrah-chart-unavailable">ترکیب جمعیت در دسترس نیست</p>}
      <dl className="didrah-analytical-readings">
        {population.map(({ label, text }, index) => (
          <div key={label}>
            <dt>
              {option && (index === 0 || (props.remainder && index === 1)) && (
                <i className="didrah-population-key" data-segment={index === 0 ? 'primary' : 'secondary'} aria-hidden="true" />
              )}
              {label}
            </dt>
            <dd><bdi>{text}</bdi></dd>
          </div>
        ))}
        {actual && <div><dt>نسبت واقعی</dt><dd><bdi>{actual.text}</bdi></dd></div>}
        {target && <div><dt>هدف</dt><dd><bdi>{target.text}</bdi></dd></div>}
      </dl>
    </div>
  )
}
