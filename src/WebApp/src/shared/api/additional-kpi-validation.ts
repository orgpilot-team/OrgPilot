import type { AdditionalKpiPage, AdditionalKpiItem, ChartSpec, EvidenceSnapshot } from './account-contract.ts'
import { isRecord, validateComponent } from './contract-validation.ts'
import { chartMatches, normalizedDecimal } from './presentation-validation.ts'

type Expectation = {
  snapshot: EvidenceSnapshot
  scopeId: string
  cutoff: string
  from: string
  through: string
  after?: string
  limit: number
}

const text = (value: string) => value.trim().length > 0
const decimal = (value: string) => /^-?(?:0|[1-9]\d*)(?:\.\d+)?$/.test(value) && value.length <= 64
const day = (value: string) => Date.parse(value + 'T00:00:00Z') / 86_400_000

export function additionalKpiEnvelope(value: unknown): unknown {
  if (!isRecord(value) || !Array.isArray(value.items)) return value
  return { ...value, items: value.items.map(item => {
    if (!isRecord(item)) return item
    const { chartPresentation: _chartPresentation, ...envelope } = item
    return envelope
  }) }
}

function validChart(chart: ChartSpec, item: AdditionalKpiItem, expected: Expectation): boolean {
  const { definition, visualization, points } = item
  return chartMatches(chart, { contentType: 'dashboard', contentId: 'additional/' + definition.kpiId,
    contentVersion: chart.sourceVersion, scopeRef: expected.scopeId, snapshotId: expected.snapshot.id }) &&
    text(chart.sourceVersion) && chart.type === visualization.chartType && chart.measureRef === definition.kpiId &&
    chart.unit === definition.unit && (chart.axis.displayPrecision ?? null) === definition.precision &&
    chart.targetLine === null && chart.series.length === 1 && chart.series[0].id === definition.kpiId &&
    chart.categories.length === points.length && chart.categories.every((category, i) => {
      const row = points[i], point = chart.series[0].points[i]
      return category.id === row.period && category.labelFa === row.period && point.value !== null &&
        normalizedDecimal(point.value) === normalizedDecimal(row.value) &&
        point.lineage.queryId === row.sourceQueryId &&
        point.lineage.evidenceRef === row.id
    })
}

/** Bind the native KPI page and its exact evidence to the selected scope and snapshot.
 * Independent semantic chart failures do not replace the validated observations. */
export function readAdditionalKpiPage(value: unknown, expected: Expectation): AdditionalKpiPage | null {
  if (!validateComponent('AdditionalKpiPage', additionalKpiEnvelope(value))) return null
  const result = value as AdditionalKpiPage
  const count = day(expected.through) - day(expected.from) + 1
  if (result.snapshot.id !== expected.snapshot.id || result.snapshot.organizationVersion !== expected.snapshot.organizationVersion ||
    result.snapshot.policyVersion !== expected.snapshot.policyVersion || result.scopeId !== expected.scopeId ||
    result.from !== expected.from || result.through !== expected.through || result.through > expected.cutoff ||
    !Number.isInteger(count) || count < 1 || count > 31 || !Number.isInteger(expected.limit) ||
    expected.limit < 1 || expected.limit > 10 || result.items.length > expected.limit) return null
  let previous = expected.after ?? ''
  const items: AdditionalKpiItem[] = []
  for (const item of result.items) {
    const { definition, visualization, points } = item
    if (!/^P_[A-Za-z0-9_-]*$/.test(definition.kpiId) || definition.kpiId.length > 64 || definition.kpiId <= previous ||
      !text(definition.definitionId) || !text(definition.label) || !text(definition.unit) || !text(item.queryId) ||
      visualization.kpiId !== definition.kpiId || visualization.definitionId !== definition.definitionId ||
      points.length > count || !['available', 'incomplete', 'data_unavailable'].includes(item.outcome) ||
      (item.outcome === 'available' ? points.length !== count : item.outcome === 'incomplete' ?
        points.length === 0 || points.length >= count : points.length !== 0)) return null
    previous = definition.kpiId
    const ids = new Set<string>()
    let prior = ''
    for (const point of points) {
      if (point.scopeId !== expected.scopeId || point.measure !== definition.kpiId ||
        point.definitionId !== definition.definitionId || point.unit !== definition.unit ||
        point.precision !== definition.precision || point.dimensionType !== null || point.dimensionValue !== null ||
        point.period < result.from || point.period > result.through || point.period <= prior ||
        !decimal(point.value) || !text(point.id) || ids.has(point.id) || !text(point.sourceQueryId)) return null
      ids.add(point.id)
      prior = point.period
    }
    const charts = item.charts
    const valid = item.outcome === 'available' && charts.length === 1 && item.chartUnavailableCode === null &&
      validChart(charts[0], item, expected)
    items.push(valid ? item : { ...item, charts: [],
      chartUnavailableCode: item.chartUnavailableCode ?? 'chart_unavailable' })
  }
  if (result.nextCursor !== null && (result.items.length !== expected.limit || result.nextCursor !== previous)) return null
  return { ...result, items }
}
