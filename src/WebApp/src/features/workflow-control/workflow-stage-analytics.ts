import type {
  Measure, MetricRow, WorkflowId, WorkflowRecordSelection, WorkflowSnapshot, WorkflowStage,
} from './workflow-control-model'
import primaryMetricIds from './workflow-primary-metrics.json'
import { metricForDisplay } from './workflow-presentation'

function stageMetric(snapshot: WorkflowSnapshot, workflowId: WorkflowId, stage: WorkflowStage, row: MetricRow) {
  const { resultId } = row
  const result = snapshot.results[resultId]
  const { metricId, populationId } = result
  const records = stage.recordSelections.filter((selection) => selection.resultId === resultId)
    .map(({ groupId }): WorkflowRecordSelection => ({
      snapshotId: snapshot.snapshot.id, workflowId,
      stageId: stage.id, resultId, populationId, groupId,
    }))

  // The R4 relevance flag does not establish inspection population or episode alignment.
  const relation = stage.id === 'WF2.2' && metricId === 'K_WH_INSPECT_MED' ? 'contextual' : row.relation
  return {
    id: resultId, relation, result, definition: snapshot.definitions[metricId],
    population: snapshot.populations[populationId], value: metricForDisplay(snapshot, resultId).value, records,
  }
}

export type StageMetric = ReturnType<typeof stageMetric>
type GroupReading = { groupId: string; measure: Measure<number> }

export function ratioGroups(metric: StageMetric) {
  const { reading } = metric.result
  if (metric.definition.unit !== 'percent' || reading.kind !== 'scalar' ||
      !reading.numeratorGroupId || !reading.denominatorGroupId) return
  const { groups } = metric.population
  const numerator = reading.numeratorGroupId
  const denominator = reading.denominatorGroupId
  const remainder = numerator === 'within-sla' ? 'late' : 'other'
  const parts: GroupReading[] = [{ groupId: numerator, measure: groups[numerator] }]
  if (groups[remainder]) parts.push({ groupId: remainder, measure: groups[remainder] })
  return { parts, total: { groupId: denominator, measure: groups[denominator] } }
}

export function stageAnalytics(snapshot: WorkflowSnapshot, workflowId: WorkflowId, stage: WorkflowStage,
  section: 'primary' | 'supplementary') {
  const metrics = stage.rows.map((row) => stageMetric(snapshot, workflowId, stage, row))
  const primary = primaryMetricIds[stage.id]
    .map((metricId) => metrics.find(({ result }) => result.metricId === metricId && !result.dimension))
    .filter((metric) => metric !== undefined)
  if (section === 'primary') return { metrics: primary, flow: undefined, partition: undefined }

  const primaryResults = new Set(primary.map(({ id }) => id))
  const selected = metrics.filter(({ id }) => !primaryResults.has(id))
  // The flow can use stock already visible in a primary row. Each step retains its own source.
  const flow = workloadFlow(metrics)
  const partition = stage.id === 'WF3.4' ? closingOutcomes(selected) : undefined
  const ratioMembers = new Set(metrics.flatMap((metric) => {
    if (metric.relation !== 'supplementary') return []
    const ratio = ratioGroups(metric)
    return ratio ? [ratio.total, ...ratio.parts].map(({ groupId }) => `${metric.result.populationId}:${groupId}`) : []
  }))
  const chartMembers = new Set([
    ...(flow ? [flow.opening.id, flow.incoming.id, flow.completed.id, flow.closing.id,
      ...(flow.exits.length === 1 ? [flow.exits[0].id] : [])] : []),
    ...(partition ? [partition.total.id, ...partition.parts.map(({ id }) => id)] : []),
  ])
  return {
    metrics: selected.filter((metric) =>
      (metric.result.metricId !== 'K_OPS_PICK_MED' || !duplicatesPickingMedian(metric, metrics)) &&
      (metric.records.length > 0 || !chartMembers.has(metric.id) &&
        !(metric.result.reading.kind === 'count' &&
          ratioMembers.has(`${metric.result.populationId}:${metric.result.reading.groupId}`)))),
    flow, partition,
  }
}

function duplicatesPickingMedian(metric: StageMetric, metrics: StageMetric[]) {
  // Both registered SQL definitions use the same order fact and interval. Keep a distinct reading if supplied.
  const direct = metrics.find(({ result }) => result.metricId === 'K_WH_PICK_MED')
  return direct && metric.records.length === 0 &&
    metric.value.value === direct.value.value && metric.value.availability === direct.value.availability &&
    metric.value.freshness === direct.value.freshness &&
    metric.population.groups.contributing?.value === direct.population.groups.contributing?.value &&
    JSON.stringify(metric.population.coverage) === JSON.stringify(direct.population.coverage) &&
    JSON.stringify(metric.population.period) === JSON.stringify(direct.population.period) &&
    JSON.stringify(metric.definition.rule) === JSON.stringify(direct.definition.rule) &&
    JSON.stringify(metric.result.evaluation) === JSON.stringify(direct.result.evaluation)
}

function workloadFlow(metrics: StageMetric[]) {
  const find = (key: string) => metrics.find(({ result }) => !result.dimension && result.metricId === `stage.${key}`)
  const opening = find('opening')
  const incoming = find('entered')
  const completed = find('completed')
  const closing = find('open')
  const exits = [find('cancelled') ?? find('other-exit'), find('abandonment-exit')]
    .filter((metric) => metric !== undefined)
  if (opening && incoming && completed && closing && exits.length) return { opening, incoming, completed, closing, exits }
}

function closingOutcomes(metrics: StageMetric[]) {
  const total = metrics.find(({ result }) => result.metricId === 'stage.completed')
  const parts = metrics.filter(({ result }) => result.metricId === 'stage.won' || result.metricId === 'stage.lost')
  if (total && parts.length === 2 && parts.every(({ result }) => result.populationId === total.result.populationId)) {
    return { total, parts }
  }
}
