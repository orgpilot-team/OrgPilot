import type { LineSeriesOption } from 'echarts/charts'
import type { PropsWithChildren } from 'react'
import { useMemo } from 'react'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import { ChartHost } from './ChartHost'
import { useSalesChartAnimation, useSalesChartMotion } from './SalesChartMotion'
import type { SalesChartAnimation } from './SalesChartPresentation'
import type { ChartOption } from './echarts-runtime'
import { createLineChartOption } from './line-chart-option'
import type { TrendFrame, TrendValues } from './line-chart-option'
import './line-chart.css'

type LineChartProps = PropsWithChildren<{
  name: string
  option: ChartOption
  accepted: TrendValues
  identity: string
  structure: string
  events?: NonNullable<LineSeriesOption['markPoint']>['data']
  animation?: SalesChartAnimation
  className?: string
}>

export function LineChart({ name, option, accepted, identity, structure, events, animation, className, children }: LineChartProps) {
  const { theme } = useDidrahTheme()
  const model = useMemo(() => {
    const frame: TrendFrame = { reveal: 1 }
    const styled = createLineChartOption(option, theme, frame)
    const canonical = styled !== option
    const trend = canonical && theme === 'dark' ? { accepted, frame, events } : undefined
    return { option: styled, trend, canonical }
  }, [accepted, option, theme, events])
  const { enabled, frameRate, replay } = useSalesChartAnimation(Boolean(model.trend), animation)
  const request = useMemo(() => ({
    ...model, identity, structure, enabled, frameRate, replay,
  }), [model, identity, structure, enabled, frameRate, replay])
  const animated = useSalesChartMotion(request)

  return (
    <div className={['didrah-line-chart', className].filter(Boolean).join(' ')}>
      {children}
      <ChartHost name={name} {...(model.canonical ? animated : { option: model.option })} />
    </div>
  )
}
