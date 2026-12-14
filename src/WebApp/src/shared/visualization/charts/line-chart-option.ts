import { CustomChart } from 'echarts/charts'
import type { BarSeriesOption, CustomSeriesOption, LineSeriesOption, PieSeriesOption } from 'echarts/charts'
import { use } from 'echarts/core'
import type { ThemeName } from '../../design-system/tokens/theme-contract'
import { chartThemes, luminousChartAxisLabel } from './chart-theme'
import type { ChartOption } from './echarts-runtime'

use([CustomChart])

type Stops = ReadonlyArray<readonly [number, string]>
type Plot = { x: number; y: number; width: number; height: number }
type Point = { x: number; y: number }
type RenderItem = NonNullable<CustomSeriesOption['renderItem']>
export type TrendValues = Record<string, (number | null)[]>
export type TrendFrame = { reveal: number; values?: TrendValues }
export type TrendRevealDirection = 'left-to-right' | 'right-to-left'
export type TrendLineAppearance = { fill: 'none' | 'area'; interpolation: 'linear' | 'monotone' | 'step' }

export function trendRevealBounds(plot: Plot, progress: number, direction: TrendRevealDirection): Plot {
  const width = plot.width * progress
  return { ...plot, x: direction === 'right-to-left' ? plot.x + plot.width - width : plot.x, width }
}

// Scale the approved NeuroAI stroke and blur dimensions to the live plot width.
const referencePlotWidth = 1376
const darkLineColors = { current: '#4169FF', previous: '#008697' }

const darkLineStyle = {
  strokeWidth: 0.9,
  halo: { width: 8, blur: 9.5, opacity: .2 },
  highlightWidth: .38,
  highlightOffset: -.15,
}
const darkCurrent = {
  area: [
    [0, '#1E1CFEB3'], [.38, '#2422E978'], [.74, '#13158A29'], [1, '#0B0D5000'],
  ] satisfies Stops,
  halo: '#7A7BFF',
  highlight: [[0, '#8885FFC0'], [.55, '#7775FF95'], [1, '#6663FF70']] satisfies Stops,
}
const darkPrevious = {
  area: [
    [0, '#0ee9ff3d'], [.32, '#05c8dd30'], [.62, '#03c3da30'], [.81, '#007ba730'], [1, '#002b4908'],
  ] satisfies Stops,
  halo: '#00dbe9',
  highlight: [[0, '#70DCE7C0'], [.55, '#59C5D195'], [1, '#3DB0C170']] satisfies Stops,
}
const gridFade: Stops = [[0, '#ffffffb0'], [.22, '#fff'], [.83, '#fffc'], [1, '#ffffff75']]

function layer(plot: Plot, dpr: number, z2: number, image = document.createElement('canvas')) {
  const { x, y, width, height } = plot
  const pixelWidth = Math.ceil(width * dpr)
  const pixelHeight = Math.ceil(height * dpr)
  if (image.width !== pixelWidth) image.width = pixelWidth
  if (image.height !== pixelHeight) image.height = pixelHeight
  const context = image.getContext('2d')
  if (!context) return
  context.setTransform(pixelWidth / width, 0, 0, pixelHeight / height, 0, 0)
  context.clearRect(0, 0, width, height)
  return { context, element: { type: 'image' as const, z2, style: { image, x, y, width, height } } }
}

function addStops(gradient: CanvasGradient, stops: Stops) {
  for (const [offset, color] of stops) gradient.addColorStop(offset, color)
  return gradient
}

function fadeHorizontally(context: CanvasRenderingContext2D, plot: Plot, stops: Stops) {
  context.save()
  context.globalCompositeOperation = 'destination-in'
  context.fillStyle = addStops(context.createLinearGradient(0, 0, plot.width, 0), stops)
  context.fillRect(0, 0, plot.width, plot.height)
  context.restore()
}

function plotBounds(system: Parameters<RenderItem>[0]['coordSys']): Plot | undefined {
  if (system.type !== 'cartesian2d') return
  const plot = system as typeof system & Plot
  if (plot.width > 0 && plot.height > 0) return plot
}

function drawGrid(categoryCount: number, min: number, max: number, interval: number, categoryStep: number): RenderItem {
  let cached: ReturnType<typeof layer>
  let lastLayout = ''
  return ({ coordSys }, api) => {
    const plot = plotBounds(coordSys)
    if (!plot) return
    const dpr = api.getDevicePixelRatio()
    const layout = JSON.stringify([plot.x, plot.y, plot.width, plot.height, dpr])
    if (layout === lastLayout) return cached?.element
    const grid = layer(plot, dpr, 3, cached?.element.style.image)
    if (!grid) return
    cached = grid
    lastLayout = layout

    const { context } = grid
    const { width, height, x, y } = plot
    const scale = Math.max(.4, width / referencePlotWidth)
    context.strokeStyle = '#456ab8'
    context.lineWidth = .75
    context.setLineDash([7 * scale, 4.3 * scale])
    const tickCount = Math.round((max - min) / interval)
    for (let index = 0; index <= tickCount; index++) {
      const tick = min + index * interval
      const ordinate = api.coord([0, tick])[1] - y
      context.globalAlpha = index === tickCount ? .15 : .25
      context.beginPath()
      context.moveTo(0, ordinate)
      context.lineTo(width, ordinate)
      context.stroke()
    }
    context.globalAlpha = .22
    context.setLineDash([6 * scale, 4.3 * scale])
    context.beginPath()
    for (let index = categoryStep; index < categoryCount - 1; index += categoryStep) {
      const abscissa = api.coord([index, 0])[0] - x
      context.moveTo(abscissa, 0)
      context.lineTo(abscissa, height)
    }
    context.stroke()
    context.setLineDash([])
    context.globalAlpha = .22
    context.beginPath()
    context.moveTo(width - .5, 0)
    context.lineTo(width - .5, height)
    context.stroke()
    context.globalAlpha = 1
    fadeHorizontally(context, plot, gridFade)
    return grid.element
  }
}

function tangent(points: Point[], index: number) {
  const point = points[index]
  const before = points[index - 1]
  const after = points[index + 1]
  if (!before) return after ? after.y - point.y : 0
  if (!after) return point.y - before.y
  const incoming = point.y - before.y
  const outgoing = after.y - point.y
  if (Math.sign(incoming) !== Math.sign(outgoing)) return 0
  return Math.sign(incoming) * Math.min(Math.abs(incoming), Math.abs(outgoing))
}

function drawSeries(line: PeriodLine, position: number, direction: TrendRevealDirection, appearance: TrendLineAppearance, frame: TrendFrame): RenderItem {
  const isCurrent = position === 0
  const color = trendSeriesColor('dark', position)
  const lighting = position < 2 ? (isCurrent ? darkCurrent : darkPrevious) : {
    area: [[0, `${color}70`], [1, `${color}00`]] satisfies Stops,
    halo: color,
    highlight: [[0, color], [1, `${color}7f`]] satisfies Stops,
  }
  let cached: { area: ReturnType<typeof layer>; stroke: NonNullable<ReturnType<typeof layer>> } | undefined
  let lastLayout = ''
  let lastValues: PeriodLine['data']
  return ({ coordSys }, api) => {
    const plot = plotBounds(coordSys)
    if (!plot) return
    const { x, y, width, height } = plot
    const dpr = api.getDevicePixelRatio()
    const values = frame.values?.[line.id] ?? line.data
    const clipPath = frame.reveal < 1 ? {
      type: 'rect' as const,
      shape: trendRevealBounds(plot, frame.reveal, direction),
    } : false
    const layout = JSON.stringify([x, y, width, height, dpr])
    if (cached && layout === lastLayout && values === lastValues) {
      const { area, stroke } = cached
      return { type: 'group', clipPath, children: area ? [area.element, stroke.element] : [stroke.element] }
    }
    const area = appearance.fill === 'area' ? layer(plot, dpr, isCurrent ? 0 : 1, cached?.area?.element.style.image) : undefined
    const stroke = layer(plot, dpr, isCurrent ? 5 : 4, cached?.stroke.element.style.image)
    if (!stroke || (appearance.fill === 'area' && !area)) return
    cached = { area, stroke }
    lastLayout = layout
    lastValues = values

    const zero = api.coord([0, 0])[1] - y
    // Keep the fill within the chosen axis range when zero is outside it.
    const baseline = Math.min(height, Math.max(0, zero))
    const linePath = new Path2D()
    const areaPath = new Path2D()
    const segments: Point[][] = []
    let segment: Point[] = []
    let top = baseline
    let bottom = baseline

    values.forEach((value, index) => {
      if (typeof value !== 'number' || !Number.isFinite(value)) {
        segment = []
        return
      }
      const point = api.coord([index, value])
      if (segment.length === 0) segments.push(segment)
      segment.push({ x: point[0] - x, y: point[1] - y })
      top = Math.min(top, point[1] - y)
      bottom = Math.max(bottom, point[1] - y)
    })

    for (const points of segments) {
      const first = points[0]
      const last = points[points.length - 1]
      const curve = new Path2D()
      curve.moveTo(first.x, first.y)
      for (let index = 1; index < points.length; index++) {
        const before = points[index - 1]
        const after = points[index]
        if (appearance.interpolation === 'monotone') {
          const handle = (after.x - before.x) / 3
          // Keep both control points between the observations to prevent overshoot.
          curve.bezierCurveTo(
            before.x + handle, before.y + tangent(points, index - 1) / 3,
            after.x - handle, after.y - tangent(points, index) / 3,
            after.x, after.y,
          )
        } else {
          if (appearance.interpolation === 'step') curve.lineTo(after.x, before.y)
          curve.lineTo(after.x, after.y)
        }
      }
      linePath.addPath(curve)
      if (!area) continue
      curve.lineTo(last.x, baseline)
      curve.lineTo(first.x, baseline)
      curve.closePath()
      areaPath.addPath(curve)
    }

    if (area && top < baseline) {
      const crossesZero = bottom > baseline
      if (crossesZero) {
        area.context.save()
        area.context.beginPath()
        area.context.rect(0, 0, width, baseline)
        area.context.clip()
      }
      area.context.fillStyle = addStops(area.context.createLinearGradient(0, top, 0, baseline), lighting.area)
      area.context.fill(areaPath)
      if (crossesZero) area.context.restore()
    }
    if (area && bottom > baseline) {
      area.context.save()
      area.context.beginPath()
      area.context.rect(0, baseline, width, height - baseline)
      area.context.clip()
      area.context.fillStyle = addStops(area.context.createLinearGradient(0, bottom, 0, baseline), lighting.area)
      area.context.fill(areaPath)
      area.context.restore()
    }

    const scale = Math.max(.4, width / referencePlotWidth)
    const { context } = stroke
    context.lineCap = 'round'
    context.lineJoin = 'round'
    context.globalAlpha = darkLineStyle.halo.opacity
    context.filter = `blur(${darkLineStyle.halo.blur * dpr}px)`
    context.strokeStyle = lighting.halo
    context.lineWidth = darkLineStyle.halo.width
    context.stroke(linePath)
    context.filter = 'none'
    context.globalAlpha = 1
    context.strokeStyle = color
    context.lineWidth = darkLineStyle.strokeWidth
    context.stroke(linePath)

    context.fillStyle = color
    for (const points of segments) {
      if (points.length !== 1) continue
      context.beginPath()
      context.arc(points[0].x, points[0].y, 2.8 * scale, 0, Math.PI * 2)
      context.fill()
    }

    context.translate(0, darkLineStyle.highlightOffset)
    context.lineWidth = darkLineStyle.highlightWidth
    const highlightStart = top === baseline && bottom > baseline ? bottom : top
    context.strokeStyle = addStops(context.createLinearGradient(0, highlightStart, 0, baseline), lighting.highlight)
    context.stroke(linePath)

    return { type: 'group', clipPath, children: area ? [area.element, stroke.element] : [stroke.element] }
  }
}

function visualLayer(id: string, name: string, renderItem: RenderItem): CustomSeriesOption {
  return {
    type: 'custom',
    id,
    name,
    z: 1,
    silent: true,
    tooltip: { show: false, trigger: 'none' },
    // One render call for the whole layer. The native series supplies axis and tooltip values.
    data: [0],
    encode: { x: -1, y: -1, tooltip: [] },
    renderItem,
  }
}

type PeriodLine = LineSeriesOption & { id: string; data: (number | null)[] }

export function lineChartColors(theme: ThemeName) {
  const { primary, comparison } = chartThemes.light
  return theme === 'dark' ? darkLineColors : { current: primary, previous: comparison }
}

export function trendSeriesColor(theme: ThemeName, index: number) {
  const { current, previous } = lineChartColors(theme)
  const colors = chartThemes[theme].colors
  return [current, previous, colors['brand-primary'], colors['accent-cyan-content']][index % 4]
}

function isPeriodLine(series: LineSeriesOption | CustomSeriesOption | BarSeriesOption | PieSeriesOption | undefined,
  presentation?: TrendLineAppearance): series is PeriodLine {
  return series?.type === 'line' && typeof series.id === 'string' && (presentation !== undefined || series.id === 'current' || series.id === 'previous')
    && (series.xAxisIndex ?? 0) === 0 && (series.yAxisIndex ?? 0) === 0
    && Array.isArray(series.data)
    && series.data.every((value) => value === null || (typeof value === 'number' && Number.isFinite(value)))
}

/** Style numeric period series on one category axis and one value axis. Keep other series native. */
export function createLineChartOption(option: ChartOption, theme: ThemeName, frame: TrendFrame,
  direction: TrendRevealDirection = 'left-to-right', appearance?: TrendLineAppearance): ChartOption {
  const xAxis = Array.isArray(option.xAxis) ? option.xAxis[0] : option.xAxis
  const yAxis = Array.isArray(option.yAxis) ? option.yAxis[0] : option.yAxis
  if (xAxis?.type !== 'category' || yAxis?.type !== 'value') return option
  if ((Array.isArray(option.xAxis) && option.xAxis.length > 1) || (Array.isArray(option.yAxis) && option.yAxis.length > 1)) return option
  const { min, max, interval } = yAxis
  if (typeof min !== 'number' || typeof max !== 'number' || typeof interval !== 'number'
    || ![min, max, interval].every(Number.isFinite) || max <= min || interval <= 0) return option
  const series = Array.isArray(option.series) ? option.series : [option.series]
  const lines = series.filter((item): item is PeriodLine => isPeriodLine(item, appearance))
  if (!lines.length) return option

  const dark = theme === 'dark'
  const position = (line: PeriodLine) => appearance ? lines.indexOf(line) : Number(line.id === 'previous')
  const visualLines = dark ? lines.map((line) => visualLayer(
    `${line.id}-lighting`, String(line.name),
    drawSeries(line, position(line), direction, appearance ?? { fill: 'area', interpolation: 'monotone' }, frame),
  )) : []
  const labelInterval = xAxis.axisLabel?.interval
  const categoryStep = typeof labelInterval === 'number' ? Math.max(1, labelInterval + 1) : 1
  const styledSeries = series.filter((item) => item !== undefined).map((line) => {
    if (!isPeriodLine(line, appearance)) return line
    const current = position(line) === 0
    const color = trendSeriesColor(theme, position(line))
    const symbolSize = current ? 8 : 5
    const base: LineSeriesOption = {
      ...line,
      connectNulls: false,
      showSymbol: false,
      itemStyle: { ...line.itemStyle, color },
    }
    if (dark) {
      return {
        ...base,
        lineStyle: { opacity: 0 },
        areaStyle: undefined,
        emphasis: { ...line.emphasis, lineStyle: { opacity: 0 } },
        symbolSize,
      } satisfies LineSeriesOption
    }
    const isolated = line.data.map((value, index) => value !== null && line.data[index - 1] == null && line.data[index + 1] == null)
    const showSymbol = isolated.some(Boolean)
    return {
      ...base,
      showSymbol,
      symbolSize: showSymbol ? (_value, point) => isolated[point.dataIndex] ? 5 : 0 : symbolSize,
      lineStyle: current ? { color, width: 1.65 } : { color, width: 2, type: 'dashed' },
      areaStyle: (appearance ? appearance.fill === 'area' : current) ? {
        color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [
          { offset: 0, color: `${color}29` }, { offset: 1, color: `${color}00` },
        ] },
      } : undefined,
    } satisfies LineSeriesOption
  })

  return {
    ...option,
    animation: false,
    backgroundColor: 'transparent',
    tooltip: option.tooltip && { ...option.tooltip, trigger: 'axis', renderMode: 'html', confine: true },
    xAxis: dark ? { ...xAxis, axisLabel: { ...xAxis.axisLabel, color: luminousChartAxisLabel }, axisLine: { show: false } } : xAxis,
    yAxis: dark
      ? { ...yAxis, axisLabel: { ...yAxis.axisLabel, color: luminousChartAxisLabel }, splitLine: { show: false } }
      : { ...yAxis, splitLine: { ...yAxis.splitLine, lineStyle: { ...yAxis.splitLine?.lineStyle, type: 'dashed' } } },
    series: dark ? [
      ...styledSeries,
      ...visualLines,
      visualLayer('trend-grid', '', drawGrid(xAxis.data?.length ?? 0, min, max, interval, categoryStep)),
    ] : styledSeries,
  }
}
