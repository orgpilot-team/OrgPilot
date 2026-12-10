import type { Workflow, WorkflowSnapshot, WorkflowStage } from './workflow-control-model'

export function metricForDisplay(snapshot: WorkflowSnapshot, resultId: string) {
  const result = snapshot.results[resultId]
  const definition = snapshot.definitions[result.metricId]
  const population = snapshot.populations[result.populationId]
  const value = result.reading.kind === 'count' ? population.groups[result.reading.groupId] : result.reading.observation
  const target = 'target' in definition.rule ? definition.rule.target : null
  return {
    id: resultId, unit: definition.unit, value, target,
    severity: result.evaluation.severity, targetRelation: result.evaluation.targetDeviation?.relation,
  }
}

export function workflowHeadline(snapshot: WorkflowSnapshot, workflow: Workflow) {
  const kpi = metricForDisplay(snapshot, workflow.kpiResultId)
  const window = snapshot.populations[snapshot.results[workflow.kpiResultId].populationId].period
  if (window.kind === 'as-of' || kpi.target === null) throw new Error('Invalid workflow headline')
  return { kpi: { ...kpi, target: kpi.target }, window, bottleneckCount: workflow.bottleneckSummary.count }
}

export function stageBottleneck(stage: WorkflowStage) {
  return stage.bottlenecks[0].outcome
}

export function stageSla(snapshot: WorkflowSnapshot, stage: WorkflowStage) {
  const row = stage.rows.find(({ resultId }) => {
    const result = snapshot.results[resultId]
    return result.metricId === 'stage.sla' && !result.dimension
  })
  return row && metricForDisplay(snapshot, row.resultId).value
}
