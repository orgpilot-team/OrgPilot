import { useMemo } from 'react'
import type { CSSProperties } from 'react'
import { useDidrahTheme } from '../../design-system/theme/DidrahThemeProvider'
import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { ChartHost } from '../charts/ChartHost'
import { chartThemes } from '../charts/chart-theme'
import { axisRange } from '../charts/chart-value-axis'
import type { ChartOption } from '../charts/echarts-runtime'
import { formatNumber, horizontalOption, readingTooltip } from './analytical-chart-option'
import './analytical-visualization.css'

type CategoryReading = { label: string; value: number | null; text: string; population?: string }
type CategoryBreakdownProps = { items: readonly CategoryReading[] } & (
  | { mode: 'parts'; total: number }
  | { mode: 'independent'; maximum: number; formatAxis?: (value: number) => string }
)

function isPlottable(value: number | null): value is number {
  return value !== null && Number.isFinite(value) && value >= 0
}

export function categoryBreakdownOption(props: CategoryBreakdownProps, theme: ThemeName): ChartOption | undefined {
  const { items, mode } = props
  const maximum = mode === 'parts' ? props.total : props.maximum
  if (!(Number.isFinite(maximum) && maximum > 0) || items.length === 0) return
  const { colors, theme: chartTheme } = chartThemes[theme]
  const scale = { min: 0, max: maximum, interval: axisRange([maximum]).interval }

  if (mode === 'parts') {
    const sum = items.reduce((result, { value }) => result + (isPlottable(value) ? value : NaN), 0)
    if (!Number.isFinite(sum) || Math.abs(sum / maximum - 1) >= 1e-8) return
    return {
      ...horizontalOption(theme, scale),
      tooltip: readingTooltip(({ seriesIndex }) => {
        const item = seriesIndex === undefined ? undefined : items[seriesIndex]
        return item && {
          title: item.label,
          rows: [{ label: 'مقدار', value: item.text }, { label: 'کل جمعیت', value: formatNumber(maximum) }],
        }
      }),
      series: items.map(({ value, label }, index) => ({
        type: 'bar',
        name: label,
        stack: 'parts',
        barWidth: 12,
        data: [value],
        itemStyle: {
          color: colors[index === 0 ? 'brand-primary' : 'text-muted'],
          borderColor: colors['surface-input'],
          borderWidth: 1,
        },
      })),
    }
  }

  const values = items.map(({ value }) => isPlottable(value) && value <= maximum ? value : null)
  if (values.every((value) => value === null)) return
  const textStyle = { ...chartTheme.textStyle, fill: chartTheme.categoryAxis.axisLabel.color, verticalAlign: 'middle' as const }

  return {
    ...horizontalOption(theme, scale, props.formatAxis, items.map(({ label }) => label)),
    tooltip: readingTooltip(({ dataIndex }) => {
      const item = items[dataIndex]
      return item && {
        title: item.label,
        rows: [
          { label: 'مقدار', value: item.text },
          ...(item.population ? [{ label: 'جمعیت', value: item.population }] : []),
        ],
      }
    }),
    series: [
      {
        type: 'custom',
        data: values.map((value, index) => [value ?? 0, index]),
        renderItem: ({ dataIndex }, api) => {
          const item = items[dataIndex]
          const [left, y] = api.coord([0, dataIndex])
          const [right] = api.coord([maximum, dataIndex])
          const [end] = api.coord([values[dataIndex] ?? 0, dataIndex])
          return {
            type: 'group',
            children: [
              {
                type: 'text',
                style: {
                  ...textStyle, x: right, y: y - 10, text: item.label, align: 'right',
                  width: (right - left) * 0.65, overflow: 'truncate',
                },
              },
              {
                type: 'text',
                style: {
                  ...textStyle, x: left, y: y - 10, text: `\u2066${item.text}\u2069`, fontWeight: 600,
                },
              },
              ...(values[dataIndex] === null ? [] : [{
                type: 'rect' as const,
                shape: { x: left, y: y + 2, width: end - left, height: 9 },
                style: { fill: colors['brand-primary'] },
              }]),
            ],
          }
        },
      },
    ],
  }
}

export function CategoryBreakdown(props: CategoryBreakdownProps) {
  const { theme } = useDidrahTheme()
  const option = useMemo(() => categoryBreakdownOption(props, theme), [props, theme])
  const { items, mode } = props
  const readings = (
    <dl className="didrah-analytical-readings">
      {items.map(({ label, text, population }, index) => (
        <div key={label}>
          <dt>
            {option && mode === 'parts' && (
              <i className="didrah-population-key" data-segment={index === 0 ? 'primary' : 'secondary'} aria-hidden="true" />
            )}
            {label}
          </dt>
          <dd><bdi>{text}</bdi>{population && <span className="didrah-reading-context">جمعیت {population}</span>}</dd>
        </div>
      ))}
    </dl>
  )
  const style = mode === 'independent'
    ? { '--didrah-chart-height': `${2 + items.length * 2.5}rem` } as CSSProperties
    : undefined
  return (
    <div className="didrah-category-breakdown" style={style}>
      {option
        ? <ChartHost name={mode === 'parts' ? 'اجزای جمعیت' : 'مقایسهٔ دسته‌ها'} option={option} />
        : <p className="didrah-chart-unavailable">دادهٔ کافی برای نمودار دسته‌ها در دسترس نیست</p>}
      {mode === 'independent' && option ? <details><summary>مقادیر دسته‌ها</summary>{readings}</details> : readings}
    </div>
  )
}
