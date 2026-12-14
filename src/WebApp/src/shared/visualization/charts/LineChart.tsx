import type { LineSeriesOption } from 'echarts/charts'
import type { PropsWithChildren } from 'react'
import { useMemo } from 'react'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import { ChartHost } from './ChartHost'
import { useSalesChartAnimation, useSalesChartMotion } from './SalesChartMotion'
import type { SalesChartAnimation } from './SalesChartPresentation'
import type { ChartOption } from './echarts-runtime'
import { createLineChartOption } from './line-chart-option'
import type { TrendFrame, TrendLineAppearance, TrendRevealDirection, TrendValues } from './line-chart-option'
import './line-chart.css'

type LineChartProps = PropsWithChildren<{
  name: string
  option: ChartOption
  accepted: TrendValues
  identity: string
  structure: string
  events?: NonNullable<LineSeriesOption['markPoint']>['data']
  animation?: SalesChartAnimation
  revealDirection?: TrendRevealDirection
  appearance?: TrendLineAppearance
  deferUntilVisible?: boolean
  className?: string
}>

export function LineChart({ name, option, accepted, identity, structure, events, animation, appearance, className, children, deferUntilVisible,
  revealDirection = 'left-to-right' }: LineChartProps) {
  const { theme } = useDidrahTheme()
  const model = useMemo(() => {
    const frame: TrendFrame = { reveal: 1 }
    const styled = createLineChartOption(option, theme, frame, revealDirection, appearance)
    const canonical = styled !== option
    const axis = Array.isArray(styled.xAxis) ? styled.xAxis[0] : styled.xAxis
    const startAtLastCategory = (revealDirection === 'right-to-left') !== (axis?.inverse === true)
    const trend = canonical && theme === 'dark' ? { accepted, frame, events, startAtLastCategory } : undefined
    return { option: styled, trend, canonical }
  }, [accepted, option, theme, events, revealDirection, appearance])
  const { enabled, frameRate, replay } = useSalesChartAnimation(Boolean(model.trend), animation)
  const request = useMemo(() => ({
    ...model, identity, structure: `${revealDirection}:${structure}`, enabled, frameRate, replay,
  }), [model, identity, structure, enabled, frameRate, replay, revealDirection])
  const animated = useSalesChartMotion(request)

  return (
    <div className={['didrah-line-chart', className].filter(Boolean).join(' ')}>
      {children}
      <ChartHost name={name} deferUntilVisible={deferUntilVisible} {...(model.canonical ? animated : { option: model.option })} />
    </div>
  )
}
