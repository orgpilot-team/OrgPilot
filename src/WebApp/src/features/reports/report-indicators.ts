import type { ChartSpec } from '../../shared/api/account-contract.ts'
import type { PublishedReport } from '../../shared/api/published-report-api.ts'

type Metric = PublishedReport['view']['presentation']['content']['numbers'][number]

export type IndicatorGroup = {
  key: string
  kpiId: string
  scopeId: string
  chart?: ChartSpec
  metrics: Metric[]
}

/** The report chart policy uses date categories for scalar trends and cutoff-day
 * dimension categories for comparisons. A shared KPI name alone is not lineage. */
export function metricMatchesChart(metric: Metric, chart: ChartSpec, cutoff: string) {
  if (!metric.query_id || metric.kpi_id !== chart.measureRef || metric.entity_id !== chart.scopeRef) return false
  const category = chart.type === 'line' && !metric.dim ? metric.kpi_date
    : chart.type === 'bar' && metric.dim && metric.kpi_date === cutoff ? metric.dim : null
  if (!category || !chart.categories.some(item => item.id === category)) return false
  return chart.series.some(series => series.points.some(point => point.categoryId === category &&
    point.lineage.queryId === metric.query_id && point.lineage.measureRef === metric.kpi_id &&
    point.lineage.scopeRef === metric.entity_id && point.lineage.snapshotId === chart.snapshotId &&
    point.lineage.sourceVersion === chart.sourceVersion))
}

export function reportIndicatorGroups(metrics: readonly Metric[], charts: readonly ChartSpec[], cutoff: string) {
  const remaining = new Set(metrics)
  const groups: IndicatorGroup[] = charts.map((chart, index) => {
    const matched = metrics.filter(metric => remaining.has(metric) && metricMatchesChart(metric, chart, cutoff))
    matched.forEach(metric => remaining.delete(metric))
    return { key: 'chart-' + index, kpiId: chart.measureRef, scopeId: chart.scopeRef, chart, metrics: matched }
  })
  const uncharted = new Map<string, IndicatorGroup>()
  for (const metric of remaining) {
    const key = JSON.stringify([metric.kpi_id, metric.entity_id])
    let group = uncharted.get(key)
    if (!group) {
      group = { key: 'metric-' + uncharted.size, kpiId: metric.kpi_id, scopeId: metric.entity_id, metrics: [] }
      uncharted.set(key, group)
    }
    group.metrics.push(metric)
  }
  return [...groups, ...uncharted.values()]
}
