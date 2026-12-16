import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { before, test } from 'node:test'
import { fileURLToPath } from 'node:url'
import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { init } from 'echarts'
import { build } from 'vite'
import { analyticalDisplayScenario, warehouseDay70 } from '../../src/app/design-system-lab/analytical-specimen-data.ts'
import { formatDuration } from '../../src/shared/design-system/format/format-duration.ts'
import fixture from '../../src/features/workflow-control/fixtures/workflow-reference-data.json' with { type: 'json' }

let specimenHtml
let specimenRows
let themeProvider
let TargetComparison
let targetComparisonOption
let RatioBreakdown
let ratioBreakdownOption
let categoryBreakdownOption
let FlowBalance
let waterfallBars
let waterfallOption
let chartThemes
let createProductChartOption
let createLineChartOption
let ProductCharts
let trendRevealBounds
let AssistantPanelProvider
let PresentationProvider
let AdditionalKpiSection
let ScopedTrendAnalysis
let TrendMetricButton
let ProductChartReferenceEvidence

async function loadComponents(entries) {
  const nodeEnv = process.env.NODE_ENV
  let output
  try {
    output = await build({
      root: fileURLToPath(new URL('../../', import.meta.url)),
      configFile: false,
      logLevel: 'silent',
      plugins: [{
        name: 'analytical-test-entry',
        resolveId: (id) => id === 'virtual:analytical-test' ? '\0analytical-test' : undefined,
        load: (id) => id === '\0analytical-test' ? [
          ...entries.map((entry) => `export * from ${JSON.stringify('/' + entry)}`),
          'export { DidrahThemeProvider } from "/src/shared/design-system/theme/DidrahThemeProvider.tsx"',
        ].join('\n') : undefined,
      }],
      build: {
        ssr: true,
        write: false,
        rollupOptions: {
          input: 'virtual:analytical-test',
          output: { codeSplitting: false, paths: (id) => import.meta.resolve(id) },
        },
      },
    })
  } finally {
    if (nodeEnv === undefined) delete process.env.NODE_ENV
    else process.env.NODE_ENV = nodeEnv
  }
  const chunk = output.output.find((item) => item.type === 'chunk' && item.isEntry)
  return import(`data:text/javascript;base64,${Buffer.from(chunk.code).toString('base64')}`)
}

function render(provider, component, props) {
  return renderToStaticMarkup(createElement(provider, null, createElement(component, props)))
}

before(async () => {
  const modules = await loadComponents([
    'src/app/design-system-lab/AnalyticalSpecimens.tsx',
    'src/shared/visualization/analytical/TargetComparison.tsx',
    'src/shared/visualization/analytical/RatioBreakdown.tsx',
    'src/shared/visualization/analytical/CategoryBreakdown.tsx',
    'src/shared/visualization/analytical/FlowBalance.tsx',
    'src/shared/visualization/analytical/waterfall-option.ts',
    'src/shared/visualization/charts/chart-theme.ts',
    'src/shared/visualization/charts/ProductCharts.tsx',
    'src/shared/visualization/charts/line-chart-option.ts',
    'src/app/shell/assistant-panel-context.tsx',
    'src/shared/session/PresentationContext.tsx',
    'src/features/dashboard/components/AdditionalKpiSection.tsx',
    'src/features/dashboard/components/ScopedTrendAnalysis.tsx',
    'src/features/dashboard/components/TrendPlot.tsx',
  ])
  themeProvider = modules.DidrahThemeProvider
  specimenHtml = render(themeProvider, modules.AnalyticalSpecimens)
  specimenRows = [...specimenHtml.matchAll(/<article\b[^>]*>.*?<\/article>/g)].map(([row]) => row)
  TargetComparison = modules.TargetComparison
  targetComparisonOption = modules.targetComparisonOption
  RatioBreakdown = modules.RatioBreakdown
  ratioBreakdownOption = modules.ratioBreakdownOption
  categoryBreakdownOption = modules.categoryBreakdownOption
  FlowBalance = modules.FlowBalance
  waterfallBars = modules.waterfallBars
  waterfallOption = modules.waterfallOption
  chartThemes = modules.chartThemes
  createProductChartOption = modules.createProductChartOption
  createLineChartOption = modules.createLineChartOption
  ProductCharts = modules.ProductCharts
  ProductChartReferenceEvidence = modules.ProductChartReferenceEvidence
  trendRevealBounds = modules.trendRevealBounds
  AssistantPanelProvider = modules.AssistantPanelProvider
  PresentationProvider = modules.PresentationProvider
  AdditionalKpiSection = modules.AdditionalKpiSection
  ScopedTrendAnalysis = modules.ScopedTrendAnalysis
  TrendMetricButton = modules.TrendMetricButton
})

const chartLineage = { queryId: 'query-one', evidenceRef: 'reading-one', scopeRef: 'scope-one', snapshotId: 'snapshot-one',
  sourceVersion: 'version-one', measureRef: 'measure-one' }
const productCategories = ['روز نخست', 'روز دوم', 'روز سوم'].map((labelFa, order) => ({ id: `day-${order}`, labelFa, order }))
function productSpec(type, readings) {
  return {
    schemaVersion: '1.0', policyVersion: '1', chartId: 'product-trend', sourceKind: 'dashboard', sourceId: 'dashboard',
    sourceVersion: 'version-one', scopeRef: 'scope-one', snapshotId: 'snapshot-one', measureRef: 'measure-one',
    titleFa: 'روند سفارش', unit: 'سفارش', axis: { unit: 'سفارش' }, type, categories: productCategories, targetLine: null,
    series: readings.map((values, order) => ({
      id: `series-${order}`, labelFa: order === 0 ? 'دورهٔ جاری' : 'دورهٔ قبل', unit: 'سفارش', order,
      points: values.map((value, index) => ({ categoryId: productCategories[index].id, value, lineage: chartLineage })),
    })),
  }
}

test('a plot reveals right to left independently of category order', () => {
  const plot = { x: 10, y: 20, width: 100, height: 50 }
  assert.deepEqual(trendRevealBounds(plot, .25, 'right-to-left'), { ...plot, x: 85, width: 25 })
  assert.deepEqual(trendRevealBounds(plot, .25, 'left-to-right'), { ...plot, width: 25 })
})

test('luminous columns preserve signed ranges, gaps, zero, dark recipe and exact Persian evidence', () => {
  const chart = productSpec('grouped_bar', [['-2.500', null, '0'], ['12.250', '5', '3']])
  const presentation = { kind: 'luminous-column' }
  const dark = createProductChartOption(chart, 'dark', presentation)
  const light = createProductChartOption(chart, 'light', presentation)
  for (const option of [dark, light]) {
    assert.equal(option.animation, false)
    assert.deepEqual(option.xAxis.data.map(option.xAxis.axisLabel.formatter), productCategories.map(({ labelFa }) => labelFa))
    assert.equal(option.xAxis.boundaryGap, true)
    assert.ok(option.yAxis.min < 0 && option.yAxis.max >= 12.25)
    assert.deepEqual(option.series[0].data.map((item) => item?.value ?? item), [-2.5, null, 0])
    assert.deepEqual(option.series[0].data[0].itemStyle.borderRadius, [0, 0, 4, 4])
  }
  withChart(dark, 'dark', 480, 260, (instance) => {
    const data = instance.getModel().getSeriesByIndex(0).getData()
    const y = (value) => instance.convertToPixel({ yAxisIndex: 0 }, value)
    assert.equal(data.getItemLayout(0).y, y(0))
    assert.equal(data.getItemLayout(0).height, y(-2.5) - y(0))
    assert.ok(!Number.isFinite(data.getItemLayout(1)?.height))
    assert.equal(data.getItemLayout(2).height, 0)
  })
  assert.equal(dark.series[0].data[0].itemStyle.color.y, 1)
  assert.equal(dark.series[0].itemStyle.shadowBlur, 5)
  assert.notDeepEqual(dark.series[0].itemStyle.color, dark.series[1].itemStyle.color)
  assert.equal(typeof light.series[0].itemStyle.color, 'string')
  const html = render(themeProvider, ProductCharts, { charts: [chart], unavailable: [], presentation })
  assert.match(html, /-۲٫۵۰۰/)
  assert.match(html, /ثبت نشده/)
  assert.match(html, /query-one/)
  assert.match(html, /snapshot-one/)
})

test('luminous line presentation preserves gaps and selects geometry independently of series count', () => {
  for (const readings of [[['7', null, '13']], [['7', null, '13'], ['0', '16', null]]]) {
    const chart = productSpec('line', readings)
    const presentation = { kind: 'luminous-line', fill: 'none', interpolation: 'step' }
    const option = createProductChartOption(chart, 'light', presentation)
    assert.equal(option.series.length, readings.length)
    assert.equal(option.legend, undefined)
    assert.equal(option.series[0].connectNulls, false)
    assert.deepEqual(option.series[0].data, [7, null, 13])
    assert.equal(option.series[0].step, 'end')
    assert.equal(option.series[0].areaStyle, undefined)
    const area = createProductChartOption(chart, 'light', { ...presentation, fill: 'area', interpolation: 'monotone' })
    assert.equal(area.series[0].smoothMonotone, 'x')
    assert.ok(area.series[0].areaStyle)
  }
})

test('the dark line reuses the luminous stroke and splits stepped geometry at gaps', (t) => {
  const paths = []
  class ChartPath {
    commands = []
    moveTo(...point) { this.commands.push(['move', ...point]) }
    lineTo(...point) { this.commands.push(['line', ...point]) }
    addPath(path) { this.commands.push(...path.commands) }
  }
  const context = {
    setTransform() {}, clearRect() {}, translate() {}, beginPath() {}, arc() {}, fill() {},
    createLinearGradient: () => ({ addColorStop() {} }),
    stroke: (path) => paths.push(path.commands),
  }
  Object.defineProperty(globalThis, 'document', { value: { createElement: () => ({ getContext: () => context }) }, configurable: true })
  Object.defineProperty(globalThis, 'Path2D', { value: ChartPath, configurable: true })
  t.after(() => { delete globalThis.document; delete globalThis.Path2D })

  const chart = productSpec('line', [['7', null, '13']])
  const line = { id: 'current', type: 'line', name: chart.series[0].labelFa, data: [7, 8, null, 13, 15] }
  for (const categoryAxis of ['left-to-right', 'right-to-left']) {
    const appearance = { kind: 'luminous-line', fill: 'none', interpolation: 'step', categoryAxis }
    const option = createProductChartOption(chart, 'dark', appearance)
    const styled = createLineChartOption({ ...option, series: [line] }, 'dark', { reveal: .25 }, 'right-to-left', appearance)
    const renderItem = styled.series.find(({ id }) => id === 'current-lighting').renderItem
    const plot = { type: 'cartesian2d', x: 10, y: 20, width: 100, height: 50 }
    const coord = ([index, value]) => [10 + (option.xAxis.inverse ? 4 - index : index) * 25, 70 - value]
    const visual = renderItem({ coordSys: plot }, { coord, getDevicePixelRatio: () => 1 })
    const x = (index) => coord([index, 0])[0] - plot.x
    assert.equal(visual.children.length, 1)
    assert.equal(visual.clipPath.shape.x, 85)
    assert.deepEqual(paths.at(-1), [
      ['move', x(0), 43], ['line', x(1), 43], ['line', x(1), 42],
      ['move', x(3), 37], ['line', x(4), 37], ['line', x(4), 35],
    ])
  }
})

test('reference lines respect cutoff and historical validity and retain exact tooltip values and evidence', (t) => {
  const chart = productSpec('line', [['1', null, '13.000'], ['0', '16', '7']])
  const references = [
    { kind: 'warning', date: 'day-2', value: '19.050', unit: 'سفارش', sourceQueryId: 'reference-query', evidenceRef: 'reference-reading' },
    { kind: 'target', date: 'day-1', validity: { from: 'day-0', through: 'day-1' }, value: '25.000', unit: 'سفارش' },
    { kind: 'critical', date: 'day-2', value: '21', unit: 'سفارش' },
    { kind: 'baseline', date: 'day-2', value: '8', unit: 'سفارش' },
    { kind: 'baseline', date: 'outside-range', value: '30', unit: 'سفارش' },
  ]
  const presentation = { kind: 'luminous-line', fill: 'none', interpolation: 'linear', references,
    categoryAxis: 'right-to-left', formatPointDate: (_point, series) => series.id === 'series-1' ? 'تاریخ دورهٔ قبل' : null }
  const option = createProductChartOption(chart, 'dark', presentation)
  assert.ok(option.yAxis.max >= 25)
  withChart(option, 'dark', 480, 260, (instance) => {
    const shapes = instance.getZr().storage.getDisplayList()
    const line = (color) => shapes.find(item => item.type === 'line' && item.style?.stroke === chartThemes.dark.colors[color])
    const cutoff = line('status-warning')
    const week = line('status-success')
    const x = (i) => instance.convertToPixel({ xAxisIndex: 0 }, i)
    assert.equal(cutoff.shape.y1, instance.convertToPixel({ yAxisIndex: 0 }, 19.05))
    assert.equal(cutoff.shape.y1, cutoff.shape.y2)
    assert.equal(cutoff.shape.x1, x(2))
    assert.ok(cutoff.shape.x2 > x(2) && cutoff.shape.x2 < x(1))
    assert.ok(week.shape.x2 >= x(0) && week.shape.x1 <= x(1) && week.shape.x1 > x(2))
    assert.deepEqual(cutoff.style.lineDash, [5, 4])
    assert.deepEqual(line('status-critical').style.lineDash, [5, 4])
    assert.deepEqual(line('text-secondary').style.lineDash, [1, 3])
  })
  const html = render(themeProvider, ProductCharts, { charts: [chart], unavailable: [], presentation })
  assert.match(html, /۱۹٫۰۵۰/)
  assert.match(html, /reference-query/)
  assert.match(html, /reference-reading/)
  assert.doesNotMatch(html, /outside-range/)
  installTooltipDocument(t)
  const tooltip = option.tooltip.formatter([{ dataIndex: 2, seriesId: 'reading-series-0' }, { dataIndex: 2, seriesId: 'reading-series-1' }])
  const values = tooltip.children.slice(1).map(({ children: [label, value] }) => [label.children.at(-1), value.textContent])
  assert.deepEqual(values, [['دورهٔ جاری', '۱۳٫۰۰۰'], ['دورهٔ قبل · تاریخ دورهٔ قبل', '۷'],
    ['آستانهٔ هشدار · فقط تاریخ قطع داده', '۱۹٫۰۵۰ سفارش'], ['آستانهٔ بحرانی · فقط تاریخ قطع داده', '۲۱ سفارش'],
    ['خط مبنا · فقط تاریخ قطع داده', '۸ سفارش']])
  assert.match(option.tooltip.formatter([{ dataIndex: 0 }]).children.at(-1).children[1].textContent, /۲۵٫۰۰۰/)
  assert.equal((html.match(/class="didrah-chart-legend"/g) ?? []).length, 1)
  const external = render(themeProvider, ProductCharts, { charts: [chart], unavailable: [], presentation: { ...presentation, showEvidence: false } })
  assert.doesNotMatch(external, /داده‌ها و شواهد نمودار/)
  assert.match(external, /فقط تاریخ قطع داده/)
  const evidence = render(themeProvider, ProductChartReferenceEvidence, { chart, references })
  assert.match(evidence, /reference-reading/)
  assert.match(evidence, /۲۵٫۰۰۰/)
  assert.match(evidence, /بازهٔ اعتبار/)
})

test('KPI selectors use short labels and retain the original accessible name', () => {
  const name = 'میانهٔ زمان اولین پاسخ'
  const html = render(themeProvider, TrendMetricButton, { metric: { id: 'K_ORG_FRT_MED', label: name, name } })
  assert.match(html, /aria-label="میانهٔ زمان اولین پاسخ"/)
  assert.match(html, />زمان اولین پاسخ<\/span>/)
})

test('shared product recipes preserve issued exact values when ECharts cannot plot them', () => {
  const exact = '9007199254740993.125'
  const chart = productSpec('bar', [['1', exact, '0']])
  const html = render(themeProvider, ProductCharts, { charts: [chart], unavailable: [] })
  assert.match(html, /۹۰۰۷۱۹۹۲۵۴۷۴۰۹۹۳٫۱۲۵/)
  assert.match(html, /role="status"/)
  assert.doesNotMatch(html, /didrah-chart-canvas/)

  const safe = productSpec('bar', [['1', '-4', '0']])
  const presentation = { kind: 'luminous-column', references: [
    { kind: 'baseline', date: 'day-0', value: exact, unit: 'سفارش', evidenceRef: 'exact-baseline' },
  ] }
  assert.equal(createProductChartOption(safe, 'dark', presentation).series.length, 1)
  const withReference = render(themeProvider, ProductCharts, { charts: [safe], unavailable: [], presentation })
  assert.match(withReference, /didrah-chart-canvas/)
  assert.match(withReference, /exact-baseline/)
})

test('weekly markers preserve actual values and skip missing dates in each theme', () => {
  const chart = productSpec('line', [['2.35', null, '1.47']])
  for (const theme of ['dark', 'light']) {
    const option = createProductChartOption(chart, theme, {
      kind: 'luminous-line', fill: 'none', interpolation: 'linear',
      missedCategories: chart.categories.slice(0, 2).map(c => c.id),
    })
    assert.deepEqual(option.series[0].data, [2.35, null, 1.47])
    assert.deepEqual(option.series[0].markPoint.data.map(p => p.coord), [[0, 2.35]])
    assert.equal(option.series[0].markPoint.itemStyle.color, chartThemes[theme].colors['status-warning'])
    assert.equal(option.series[0].smooth, false)
  }
})

test('scoped trend and Additional KPI surfaces withhold their cached content while reads are suspended', () => {
  const data = { kind: 'available', from: '2025-12-25', through: '2025-12-31', items: [{
    definition: { kpiId: 'P_DAILY', label: 'Cached native KPI', unit: 'count' }, points: [], charts: [],
  }] }
  const metric = { id: 'saved', name: 'Cached scoped KPI', label: 'Cached scoped KPI',
    series: [{ range: 30, rows: [], hasPrevious: false }] }
  const show = (readSuspended) => render(themeProvider, PresentationProvider, {
    value: { managedScopeType: 'unit', pageAccess: 'authorized', readSuspended },
    children: createElement(AssistantPanelProvider, { value: { openAssistant() {} } },
      createElement(ScopedTrendAnalysis, { key: 'trend', metrics: [metric], selection: { range: 30 } }),
      createElement(AdditionalKpiSection, { key: 'additional', data })),
  })
  assert.match(show(false), /Cached scoped KPI/)
  assert.match(show(false), /Cached native KPI/)
  assert.doesNotMatch(show(true), /Cached (scoped|native) KPI/)
})

test('duration formatting rounds elapsed minutes and keeps zero, absence and long values distinct', () => {
  assert.equal(formatDuration(16.83), '۱۶ ساعت و ۵۰ دقیقه')
  assert.equal(formatDuration(2.96), '۲ ساعت و ۵۸ دقیقه')
  assert.equal(formatDuration(0.25), '۱۵ دقیقه')
  assert.equal(formatDuration(12.83), '۱۲ ساعت و ۵۰ دقیقه')
  assert.equal(formatDuration(23.999), '۲۴ ساعت')
  assert.equal(formatDuration(34.44), '۳۴ ساعت و ۲۶ دقیقه')
  assert.equal(formatDuration(0), '۰ دقیقه')
  assert.equal(formatDuration(null), undefined)
  assert.equal(formatDuration(-1), undefined)
  assert.equal(formatDuration(Infinity), undefined)
})

test('the Lab readings and evaluations match the pinned aggregate and labeled scenario', () => {
  const pin = fixture.snapshots.find(({ snapshot }) => snapshot.observationDate === '2026-09-30')
  const { snapshot, definitions, results, populations } = pin
  const value = (key) => results[key].reading.observation.value
  const evaluation = (key) => results[key].evaluation
  const count = (pop, group) => populations[pop].groups[group].value
  const { pickingMedian, timelyPicking, backlog, supplementaryMedian, flow } = warehouseDay70

  assert.equal(warehouseDay70.snapshotId, snapshot.id)
  assert.equal(warehouseDay70.referenceDate, snapshot.observationDate)
  assert.deepEqual(snapshot.sourceArrivalCutoff, { kind: 'dataset-drop', throughDate: warehouseDay70.referenceDate })
  assert.equal(warehouseDay70.availableDate, '2026-10-01')
  assert.deepEqual(pickingMedian, {
    value: value('K_WH_PICK_MED'),
    target: definitions.K_WH_PICK_MED.rule.target,
    warning: definitions.K_WH_PICK_MED.rule.warning,
    critical: definitions.K_WH_PICK_MED.rule.critical,
    severity: evaluation('K_WH_PICK_MED').severity,
    deviation: evaluation('K_WH_PICK_MED').targetDeviation.difference,
  })
  assert.deepEqual(timelyPicking, {
    rate: value('K_WH_PICK_12H_PCT'),
    target: definitions.K_WH_PICK_12H_PCT.rule.target,
    severity: evaluation('K_WH_PICK_12H_PCT').severity,
    deviation: -evaluation('K_WH_PICK_12H_PCT').targetDeviation.difference,
    timely: count('WF1.2:daily', 'within-sla'),
    late: count('WF1.2:daily', 'late'),
    total: count('WF1.2:daily', 'eligible'),
  })
  assert.deepEqual(backlog, {
    value: count('K_WH_BACKLOG', 'value'),
    target: definitions.K_WH_BACKLOG.rule.target,
    warning: definitions.K_WH_BACKLOG.rule.warning,
    critical: definitions.K_WH_BACKLOG.rule.critical,
    severity: evaluation('K_WH_BACKLOG').severity,
    deviation: evaluation('K_WH_BACKLOG').targetDeviation.difference,
    observedAt: populations.K_WH_BACKLOG.period.at.slice(11, 16),
  })
  assert.deepEqual(supplementaryMedian, {
    value: value('WF1.2:elapsed-median'),
    target: definitions['stage.elapsed-median.WF1.2'].rule.target,
    severity: evaluation('WF1.2:elapsed-median').severity,
    deviation: evaluation('WF1.2:elapsed-median').targetDeviation.difference,
  })
  assert.deepEqual(flow, {
    opening: count('WF1.2:opening', 'opening'),
    incoming: count('WF1.2:entered', 'entered'),
    completed: count('WF1.2:daily', 'completed'),
    otherExits: count('WF1.2:cancelled', 'cancelled'),
    closing: count('WF1.2:closing', 'open'),
    change: count('WF1.2:closing', 'open') - count('WF1.2:opening', 'opening'),
  })
  assert.equal(warehouseDay70.overdueAtClosing, count('WF1.2:closing', 'overdue'))
  assert.deepEqual(warehouseDay70.failureRate, {
    app: value('K_SAL_PAYFAIL_BY_CH:app'),
    appOrders: count('K_SAL_PAYFAIL_BY_CH:app', 'eligible'),
    web: value('K_SAL_PAYFAIL_BY_CH:web'),
    webOrders: count('K_SAL_PAYFAIL_BY_CH:web', 'eligible'),
    overall: {
      value: value('K_SAL_PAYFAIL'),
      severity: evaluation('K_SAL_PAYFAIL').severity,
      deviation: -evaluation('K_SAL_PAYFAIL').targetDeviation.difference,
    },
  })
  assert.deepEqual(warehouseDay70.complaintMedian, {
    value: value('K_CMP_RES_MED'),
    severity: evaluation('K_CMP_RES_MED').severity,
    deviation: evaluation('K_CMP_RES_MED').targetDeviation.difference,
  })
  const scenario = fixture.scenarios['display-states']
  const sla = scenario.results.K_WH_PICK_12H_PCT
  const inspection = scenario.results.K_WH_INSPECT_MED
  assert.deepEqual(analyticalDisplayScenario.sla, {
    value: sla.reading.observation.value,
    target: scenario.definitions.K_WH_PICK_12H_PCT.rule.target,
    warning: scenario.definitions.K_WH_PICK_12H_PCT.rule.warning,
    critical: scenario.definitions.K_WH_PICK_12H_PCT.rule.critical,
    severity: sla.evaluation.severity,
    deviation: -sla.evaluation.targetDeviation.difference,
  })
  assert.deepEqual(analyticalDisplayScenario.inspectionMedian, {
    availability: inspection.reading.observation.availability,
    severity: inspection.evaluation.severity,
  })
})

test('RTL rows preserve reading order, visible status, and distinct historical context', () => {
  assert.match(specimenHtml, /تاریخ مرجع.*روز ۷۰.*دسترسی به داده.*تحویل روز ۷۱/)
  assert.match(specimenHtml, /شناسهٔ نسخهٔ اولیهٔ داده/)
  assert.ok(specimenHtml.includes(warehouseDay70.snapshotId))
  const [median, ratio, backlog, late, flow] = specimenRows
  for (const row of specimenRows) {
    assert.match(row, /dir="rtl" lang="fa" aria-labelledby="([^"]+)".*<h4 id="\1">/)
  }
  assert.match(median, /didrah-analytical-definition.*didrah-analytical-visualization.*didrah-analytical-summary/)
  assert.match(median, /میانهٔ زمان.*data-severity="critical".*بحرانی.*۱۲ ساعت و ۵۰ دقیقه بیشتر از هدف/)
  assert.match(median, /کمتر بهتر است.*role="img".*آستانهٔ هشدار.*آستانهٔ بحرانی/)
  assert.match(ratio, /آماده‌سازی تا ۱۲ ساعت.*۱۸۵.*آماده‌سازی با تأخیر.*۳۳۳.*کل آماده‌سازی‌های مشمول.*۵۱۸.*بحرانی/)
  assert.match(backlog, /زمان مشاهده.*۲۲:۰۰.*data-severity="normal".*عادی.*۴۸ سفارش بیشتر از هدف/)
  assert.doesNotMatch(late, /didrah-analytical-visualization|<button\b/)
  assert.match(late, /didrah-metric-reading.*<bdi>۳۳۳<\/bdi>/)
  assert.match(flow, /مقادیر و مانده‌ها.*آغاز روز.*۳۲۰.*ورود.*\+۳۹۷.*مانده ۷۱۷.*تکمیل.*−۵۱۸.*مانده ۱۹۹.*لغو.*−۱۱.*مانده ۱۸۸.*پایان روز.*۱۸۸.*۱۳۲.*سفارش کمتر/)
  assert.doesNotMatch(flow, /data-severity=/)
})

test('threshold, supplementary, and informational states stay distinct in the render', () => {
  assert.match(specimenHtml, /سناریوی نمایشی با دادهٔ ساختگی/)
  const [, , , , , supplementary, parts, independent, zero, long, warning, missing] = specimenRows
  assert.match(supplementary, /کمتر بهتر است.*role="img".*هدف.*ارزیابی نسبت به هدف.*data-severity="warning".*هشدار/)
  assert.doesNotMatch(supplementary, /آستانهٔ بحرانی/)
  assert.match(parts, /role="img" aria-label="اجزای جمعیت".*به‌موقع.*۱۸۵.*با تأخیر.*۳۳۳/)
  assert.match(independent, /مقادیر دسته‌ها.*اپلیکیشن.*۴٫۲۷٪.*۲۳۴.*وب.*۲٫۲۶٪.*۱۷۷/)
  assert.match(zero, /didrah-metric-reading.*<bdi>۰<\/bdi>/)
  assert.doesNotMatch(zero, /data-severity=|role="img"/)
  assert.match(long, /۳۴ ساعت و ۲۶ دقیقه/)
  assert.match(warning, /بیشتر بهتر است.*آستانهٔ بحرانی.*data-severity="warning".*هشدار/)
  assert.match(missing, /ثبت نشده.*ارزیابی‌نشده/)
})

test('a neutral comparison retains a supplied baseline without creating threshold ranges', () => {
  const props = {
    actual: { value: 0, text: '۰' },
    target: { value: 3, text: '۳' },
    baseline: { value: 1, text: '۱' },
    evaluation: 'reference',
    direction: 'higher-is-better',
  }
  const html = render(themeProvider, TargetComparison, props)
  assert.match(html, /مقدار واقعی.*<bdi>۰<\/bdi>/)
  assert.match(html, /خط مبنا.*<bdi>۱<\/bdi>/)
  assert.doesNotMatch(html, /data-severity=|بیشتر بهتر است/)
  withChart(targetComparisonOption(props, 'dark'), 'dark', 240, 72, (chart, svg) => {
    assert.match(svg, /stroke-dasharray="3,2"/)
    assertMarker(chart, chartThemes.dark.colors['brand-primary'], 0)
    assert.equal(chart.getZr().storage.getDisplayList().filter(({ style }) => style?.opacity === 0.36).length, 0)
  })
})

function withChart(option, theme, width, height, check) {
  assert.equal(option.animation, false)
  const chart = init(null, chartThemes[theme].theme, { renderer: 'svg', ssr: true, width, height })
  try {
    chart.setOption(option)
    check(chart, chart.renderToSVGString())
  } finally {
    chart.dispose()
  }
  assert.equal(chart.isDisposed(), true)
}

function assertMarker(chart, color, value) {
  const marker = chart.getZr().storage.getDisplayList().find(({ type, style }) => type === 'polygon' && style.fill === color)
  assert.ok(marker, 'actual diamond')
  assert.equal(marker.shape.points[0][0], chart.convertToPixel({ xAxisIndex: 0 }, value))
}

const number = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 2 })
const countReading = (label, value) => ({ label, value, text: number.format(value) })
const percentReading = (value) => ({ value, text: `${number.format(value)}٪` })

test('comparison marks use their quantitative coordinates and only the supplied boundaries', () => {
  const { pickingMedian, backlog } = warehouseDay70
  for (const [source, formatAxis, higher] of [
    [pickingMedian, formatDuration, false],
    [backlog, number.format, false],
    [analyticalDisplayScenario.sla, (value) => percentReading(value).text, true],
  ]) {
    const reading = (value) => ({ value, text: formatAxis(value) })
    const props = {
      actual: reading(source.value), target: reading(source.target),
      warning: reading(source.warning), critical: reading(source.critical),
      direction: higher ? 'higher-is-better' : 'lower-is-better', evaluation: 'threshold',
      severity: source.severity, formatAxis,
    }
    for (const theme of ['dark', 'light']) {
      const option = targetComparisonOption(props, theme)
      const colors = chartThemes[theme].colors
      assert.equal(option.xAxis.inverse, false)
      if (!higher) assert.ok(option.xAxis.max > source.critical)
      const width = theme === 'dark' ? 240 : 340
      withChart(option, theme, width, 72, (chart, svg) => {
        assert.ok(svg.includes(formatAxis(option.xAxis.min)))
        assert.ok(svg.includes(formatAxis(option.xAxis.max)))
        const x = (value) => chart.convertToPixel({ xAxisIndex: 0 }, value)
        const marks = chart.getZr().storage.getDisplayList()
        const referenceLines = marks.filter(({ type, style }) => type === 'line' && style.stroke === colors['text-secondary'])
        assert.deepEqual(referenceLines.map(({ shape }) => shape.x1), [source.target, source.warning, source.critical].map(x))
        const criticalBand = marks.find(({ type, style }) => type === 'rect' && style.fill === colors['status-critical'])
        assert.ok(criticalBand.shape.width > 0)
        assert.equal(criticalBand.shape.x, x(higher ? option.xAxis.min : source.critical))
        const severityRole = { critical: 'status-critical', warning: 'status-warning', normal: 'status-success' }
        assertMarker(chart, colors[severityRole[source.severity]], source.value)
      })
    }
  }
  const targetOnly = targetComparisonOption({
    actual: { value: 10, text: '۱۰' }, target: { value: 4, text: '۴' }, severity: 'warning',
    direction: 'lower-is-better', evaluation: 'target-only',
  }, 'dark')
  withChart(targetOnly, 'dark', 240, 72, (chart) => {
    const bands = chart.getZr().storage.getDisplayList().filter(({ style }) => style?.opacity === 0.36)
    assert.deepEqual(bands.map(({ style }) => style.fill).sort(), [
      chartThemes.dark.colors['status-success'], chartThemes.dark.colors['status-warning'],
    ].sort())
  })
})

test('ratio geometry retains exact counts and separates severity, population and target in both themes', () => {
  const { timelyPicking: source } = warehouseDay70
  const props = {
    numerator: countReading('به‌موقع', source.timely), remainder: countReading('با تأخیر', source.late),
    denominator: countReading('کل مشمول', source.total),
    actualPercent: percentReading(source.rate), targetPercent: percentReading(source.target), severity: source.severity,
  }
  for (const theme of ['dark', 'light']) {
    const option = ratioBreakdownOption(props, theme)
    const colors = chartThemes[theme].colors
    withChart(option, theme, 240, 72, (chart, svg) => {
      const x = (value) => chart.convertToPixel({ xAxisIndex: 0 }, value)
      const bar = chart.getModel().getSeriesByIndex(0).getData().getItemLayout(0)
      const remainder = chart.getModel().getSeriesByIndex(1).getData().getItemLayout(0)
      assert.ok(Math.abs(bar.x + bar.width - x(source.timely / source.total * 100)) < 1e-8)
      assert.ok(Math.abs(remainder.x + remainder.width - x(100)) < 1e-8)
      assert.equal(option.series[0].itemStyle.color, colors['brand-primary'])
      assert.equal(option.series[1].itemStyle.color, colors['text-muted'])
      assertMarker(chart, colors['status-critical'], 35.7)
      assert.ok(chart.getZr().storage.getDisplayList().some(({ type, shape }) => type === 'line' && shape.x1 === x(95)))
      assert.match(svg, />۰٪<.*>۱۰۰٪</s)
    })
  }
  assert.match(specimenRows[1], /data-segment="primary".*data-segment="secondary".*نسبت واقعی.*۳۵٫۷٪.*هدف.*۹۵٪/)
})

test('category bars keep labels above their own bar on a common scale and only exclusive parts are stacked', () => {
  const props = {
    mode: 'independent', maximum: 10, formatAxis: (value) => percentReading(value).text,
    items: [
      { label: 'اپلیکیشن', ...percentReading(4.27) },
      { label: 'وب', ...percentReading(2.26) },
    ],
  }
  for (const theme of ['dark', 'light']) {
    const option = categoryBreakdownOption(props, theme)
    const color = chartThemes[theme].colors['brand-primary']
    withChart(option, theme, 240, 112, (chart, svg) => {
      const elements = chart.getZr().storage.getDisplayList()
      const bars = elements.filter(({ type, style }) => type === 'rect' && style.fill === color)
      assert.equal(bars.length, 2)
      const x = (value) => chart.convertToPixel({ xAxisIndex: 0 }, value)
      for (const [index, item] of props.items.entries()) {
        const [label, value] = [item.label, item.text].map((text) => elements.find(({ type, style }) => (
          type === 'tspan' && style.text.includes(text)
        )))
        const { shape } = bars[index]
        assert.equal(shape.x, x(0))
        assert.equal(shape.x + shape.width, x(item.value))
        assert.ok(label && value, JSON.stringify(elements.filter(({ style }) => style?.text).map(({ type, style }) => [type, style.text, style.x, style.y])))
        assert.equal(label.style.y, value.style.y)
        assert.ok(label.style.y < shape.y)
      }
      assert.match(svg, />۰٪<.*>۱۰٪</s)
      chart.resize({ width: 340, height: 112, silent: true })
      assert.ok(x(10) - x(0) > bars[0].shape.width)
      chart.setOption(categoryBreakdownOption({ ...props, items: [{ label: 'وب', ...percentReading(0) }] }, theme), { notMerge: true })
      assert.match(chart.renderToSVGString(), /وب/)
    })
  }
  const parts = categoryBreakdownOption({
    mode: 'parts', total: 518, items: [countReading('به‌موقع', 185), countReading('با تأخیر', 333)],
  }, 'dark')
  assert.deepEqual(parts.series.map(({ stack, data }) => [stack, data[0]]), [['parts', 185], ['parts', 333]])
  assert.equal(categoryBreakdownOption({ mode: 'parts', total: 1, items: [countReading('الف', 2)] }, 'dark'), undefined)
})

test('zero ratios remain drawable while missing readings and unmatched balances retain text', () => {
  const zero = {
    numerator: { label: 'بخش', value: 0, text: '۰' },
    denominator: { label: 'کل', value: 20, text: '۲۰' },
    remainder: { label: 'باقی', value: 20, text: '۲۰' },
  }
  withChart(ratioBreakdownOption(zero, 'dark'), 'dark', 240, 72, (chart) => {
    assertMarker(chart, chartThemes.dark.colors['brand-primary'], 0)
  })
  const missing = render(themeProvider, RatioBreakdown, {
    numerator: { label: 'بخش', value: null, text: 'ثبت نشده' },
    denominator: { label: 'کل', value: 20, text: '۲۰' },
  })
  assert.match(missing, /بخش.*ثبت نشده.*کل.*۲۰/)
  assert.doesNotMatch(missing, /role="img"/)
  const missingComparison = render(themeProvider, TargetComparison, {
    target: { value: 3, text: '۳' }, evaluation: 'target-only', direction: 'lower-is-better',
  })
  assert.match(missingComparison, /مقدار واقعی در دسترس نیست.*هدف.*<bdi>۳<\/bdi>/)
  assert.doesNotMatch(missingComparison, /role="img"/)
  const missingFlow = flowReadings()
  missingFlow.incoming = { label: 'ورود', value: null, text: 'ثبت نشده' }
  assert.equal(waterfallBars(missingFlow), undefined)
  assert.match(render(themeProvider, FlowBalance, missingFlow), /دادهٔ کافی.*ورود.*ثبت نشده/)
  assert.equal(waterfallBars({ ...flowReadings(), closing: { label: 'پایان', value: 200, text: '۲۰۰' } }), undefined)
})

function flowReadings(values = warehouseDay70.flow) {
  const labels = { opening: 'آغاز روز', incoming: 'ورود', completed: 'تکمیل', otherExits: 'لغو', closing: 'پایان روز' }
  const number = new Intl.NumberFormat('fa-IR')
  return Object.fromEntries(Object.entries(labels).map(([key, label]) => (
    [key, { label, value: values[key], text: number.format(values[key]) }]
  )))
}

test('ECharts renders the pinned waterfall with zero-based totals and right-to-left categories in both themes', () => {
  const bars = waterfallBars(flowReadings())
  const expected = [[0, 320], [320, 717], [717, 199], [199, 188], [0, 188]]
  assert.deepEqual(bars.map(({ from, to }) => [from, to]), expected)

  for (const [theme, width] of [['dark', 240], ['light', 400]]) {
    const option = waterfallOption(bars, theme, 'سفارش')
    assert.equal(option.animation, false)
    assert.equal(option.yAxis.position, 'right')
    assert.equal(option.xAxis.axisLabel.formatter('آغاز روز'), 'آغاز\nروز')
    assert.equal(option.xAxis.axisLabel.formatter('تکمیل'), 'تکمیل')
    const { colors } = chartThemes[theme]
    assert.deepEqual(option.series[1].data.map(({ itemStyle }) => itemStyle.color), [
      colors['brand-primary'], colors['text-muted'], colors['text-muted'], colors['text-muted'], colors['brand-primary'],
    ])
    assert.deepEqual(option.series[0].markLine.data.map(([first, last]) => [first.coord, last.coord]), [
      [[0, 320], [1, 320]], [[1, 717], [2, 717]], [[2, 199], [3, 199]], [[3, 188], [4, 188]],
    ])
    const chart = init(null, chartThemes[theme].theme, { renderer: 'svg', ssr: true, width, height: 192 })
    try {
      chart.setOption(option)
      const svg = chart.renderToSVGString()
      for (const label of ['آغاز', 'روز', 'ورود', 'تکمیل', 'لغو', 'پایان', '۳۲۰', '+۳۹۷', '−۵۱۸', '−۱۱', '۱۸۸']) {
        assert.ok(svg.includes(label), `${label}: ${[...svg.matchAll(/<text[^>]*>(.*?)<\/text>/gs)].map(([, text]) => text).join('|')}`)
      }
      assert.match(svg, />۰<.*>۸۰۰</s)
      assert.equal((svg.match(/stroke-dasharray="3,2"/g) ?? []).length, 4)
      const data = chart.getModel().getSeriesByIndex(1).getData()
      const rects = bars.map((_, index) => data.getItemLayout(index))
      assert.ok(rects.every((rect, index) => index === 0 || rect.x < rects[index - 1].x))
      for (const [index, [from, to]] of expected.entries()) {
        const [bottom, top] = [Math.min(from, to), Math.max(from, to)].map((value) => chart.convertToPixel({ yAxisIndex: 0 }, value))
        assert.ok(Math.abs(rects[index].y - bottom) < 1e-8)
        assert.ok(Math.abs(rects[index].y + rects[index].height - top) < 1e-8)
      }
      chart.resize({ width: width + 130, height: 200, silent: true })
      assert.ok(chart.getModel().getSeriesByIndex(1).getData().getItemLayout(0).x > rects[0].x)
      if (width === 240) assert.equal(chart.getModel().getComponent('grid').get('bottom'), 37)
    } finally {
      chart.dispose()
    }
    assert.equal(chart.isDisposed(), true)
  }
})

test('the waterfall preserves zero and can cross a signed zero baseline', () => {
  const bars = waterfallBars(flowReadings({ opening: -5, incoming: 8, completed: 0, otherExits: 4, closing: -1 }))
  assert.deepEqual(bars.map(({ from, to }) => [from, to]), [[0, -5], [-5, 3], [3, 3], [3, -1], [0, -1]])
  assert.equal(bars[2].text, '۰')
  const option = waterfallOption(bars, 'dark')
  const chart = init(null, chartThemes.dark.theme, { renderer: 'svg', ssr: true, width: 300, height: 192 })
  try {
    chart.setOption(option)
    const { y, height } = chart.getModel().getSeriesByIndex(1).getData().getItemLayout(1)
    assert.ok(Math.abs(y - chart.convertToPixel({ yAxisIndex: 0 }, -5)) < 1e-8)
    assert.ok(Math.abs(y + height - chart.convertToPixel({ yAxisIndex: 0 }, 3)) < 1e-8)
  } finally {
    chart.dispose()
  }
})

function installTooltipDocument(t) {
  class TooltipNode {
    children = []
    style = {}
    append(...children) { this.children.push(...children) }
    setAttribute() {}
    set innerHTML(_) { assert.fail('tooltip content must be inserted as text') }
  }
  const document = { createElement: () => new TooltipNode() }
  Object.defineProperty(globalThis, 'document', { value: document, configurable: true })
  t.after(() => { delete globalThis.document })
}

test('analytical tooltips use the shared RTL DOM layout with exact factual values', (t) => {
  installTooltipDocument(t)
  const extract = (option, id) => {
    assert.equal(option.tooltip.renderMode, 'html')
    assert.equal(option.tooltip.transitionDuration, 0)
    const root = option.tooltip.formatter(id)
    assert.equal(root.dir, 'rtl')
    assert.equal(root.className, 'didrah-sales-chart-tooltip')
    const [heading, ...rows] = root.children
    return [heading.textContent, ...rows.map(({ children: [label, value] }) => [label.children.at(-1), value.textContent])]
  }
  const flow = waterfallOption(waterfallBars(flowReadings()), 'dark', 'سفارش')
  assert.deepEqual(extract(flow, { dataIndex: 2 }), [
    'تکمیل', ['تغییر', '−۵۱۸ سفارش'], ['مانده پیش از تغییر', '۷۱۷ سفارش'], ['مانده پس از تغییر', '۱۹۹ سفارش'],
  ])
  const independent = categoryBreakdownOption({
    mode: 'independent', maximum: 10,
    items: [{ label: '<b>اپلیکیشن</b>', ...percentReading(4.27), population: '۲۳۴ سفارش' }],
  }, 'dark')
  assert.deepEqual(extract(independent, { dataIndex: 0 }), [
    '<b>اپلیکیشن</b>', ['مقدار', '۴٫۲۷٪'], ['جمعیت', '۲۳۴ سفارش'],
  ])
  const ratio = ratioBreakdownOption({
    numerator: countReading('به‌موقع', 185), denominator: countReading('کل', 518),
    actualPercent: percentReading(35.7), targetPercent: percentReading(95),
  }, 'light')
  assert.deepEqual(extract(ratio, { dataIndex: 0 }), [
    'ترکیب جمعیت و نسبت', ['به‌موقع', '۱۸۵'], ['کل', '۵۱۸'], ['نسبت واقعی', '۳۵٫۷٪'], ['هدف', '۹۵٪'],
  ])
  const target = targetComparisonOption({
    name: 'سفارش‌های در صف', unit: 'سفارش', evaluation: 'target-only', direction: 'lower-is-better',
    actual: { value: 148, text: '۱۴۸' }, target: { value: 100, text: '۱۰۰' },
  }, 'light')
  assert.deepEqual(extract(target, { dataIndex: 0 }), [
    'سفارش‌های در صف', ['مقدار واقعی', '۱۴۸ سفارش'], ['هدف', '۱۰۰ سفارش'],
  ])
})

test('visual tokens resolve in both themes and the RTL grid uses logical properties', async () => {
  const src = new URL('../../src/shared/', import.meta.url)
  const read = (file) => readFile(new URL(file, src), 'utf8')
  const [visual, layout, dark, light] = await Promise.all([
    read('visualization/analytical/analytical-visualization.css'),
    read('design-system/patterns/analytical/analytical-row.css'),
    read('design-system/tokens/dark-theme.ts'),
    read('design-system/tokens/light-theme.ts'),
  ])
  for (const role of new Set([...(`${visual}\n${layout}`).matchAll(/var\(--didrah-color-([\w-]+)\)/g)].map(([, role]) => role))) {
    for (const theme of [dark, light]) assert.match(theme, new RegExp(`'${role}':`))
  }
  assert.match(layout, /border-inline:\s*1px/)
  assert.match(layout, /text-align:\s*start/)
  assert.match(visual, /\.didrah-population-key\[data-segment="secondary"\] \{\s*background:\s*var\(--didrah-color-text-muted\)/)
  assert.match(visual, /summary:focus-visible/)
})
