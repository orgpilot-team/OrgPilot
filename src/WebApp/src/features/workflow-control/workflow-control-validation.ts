import { workflowKpiIds, workflowStageIds } from './workflow-control-model.ts'
import type {
  SnapshotIdentity, WorkflowId, WorkflowRead, WorkflowRecordRequest, WorkflowRecordResult, WorkflowRecordSelection,
  WorkflowSnapshot, WorkflowSupportingRecord,
} from './workflow-control-model.ts'

type Fields = Record<string, unknown>

function record(value: unknown): value is Fields {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

function fields(value: unknown, keys: string): value is Fields {
  return record(value) && Object.keys(value).every((key) => keys.split(' ').includes(key))
}

function text(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function strings(value: unknown) {
  return Array.isArray(value) && value.every(text)
}

function oneOf(value: unknown, options: readonly string[]) {
  return typeof value === 'string' && options.includes(value)
}

function finite(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value)
}

function number(value: unknown): value is number {
  return finite(value) && value >= 0
}

function count(value: unknown): value is number {
  return number(value) && Number.isSafeInteger(value)
}

export function isObservationDate(value: unknown): value is string {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) &&
    Number.isFinite(Date.parse(value)) && new Date(value).toISOString().slice(0, 10) === value
}

function instant(value: unknown): value is string {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$/.test(value) &&
    isObservationDate(value.slice(0, 10)) && Number.isFinite(Date.parse(value))
}

export const workflowRecordPageLimit = 100
const recordSortKeys = ['business-time', 'duration-hours', 'row-ref']
const recordFilterKeys = ['event-code', 'outcome-code', 'business-time']
const recordKinds = ['order', 'order-event', 'ticket', 'ticket-event', 'lead', 'opportunity']

function recordCode(value: unknown): value is string {
  return typeof value === 'string' && /^[a-z][a-z0-9_-]{0,63}$/.test(value)
}

export function isWorkflowRecordSelection(value: unknown): value is WorkflowRecordSelection {
  return fields(value, 'snapshotId workflowId stageId resultId populationId groupId') &&
    typeof value.workflowId === 'string' && Object.hasOwn(workflowStageIds, value.workflowId) &&
    oneOf(value.stageId, workflowStageIds[value.workflowId as WorkflowId]) &&
    [value.snapshotId, value.resultId, value.populationId, value.groupId].every((id) =>
      text(id) && /^[a-zA-Z0-9._:-]{1,128}$/.test(id))
}

export function workflowRecordSelectionKey(selection: WorkflowRecordSelection): string {
  const { snapshotId, workflowId, stageId, resultId, populationId, groupId } = selection
  return JSON.stringify([snapshotId, workflowId, stageId, resultId, populationId, groupId])
}

export function isWorkflowRecordRequest(value: unknown): value is WorkflowRecordRequest {
  if (!fields(value, 'selection filters sort pageSize cursor') || !isWorkflowRecordSelection(value.selection) ||
    (value.pageSize !== undefined && (!count(value.pageSize) || value.pageSize < 1 ||
      value.pageSize > workflowRecordPageLimit)) ||
    (value.cursor !== undefined && (typeof value.cursor !== 'string' || value.cursor.length > 200))) return false

  const { sort, filters } = value
  if (sort !== undefined && (!fields(sort, 'by direction') || !oneOf(sort.by, recordSortKeys) ||
    !oneOf(sort.direction, ['asc', 'desc']))) return false
  return filters === undefined || (fields(filters, 'eventCode outcomeCode from toExclusive') &&
    (filters.eventCode === undefined || recordCode(filters.eventCode)) &&
    (filters.outcomeCode === undefined || recordCode(filters.outcomeCode)) &&
    (filters.from === undefined || instant(filters.from)) &&
    (filters.toExclusive === undefined || instant(filters.toExclusive)) &&
    !(instant(filters.from) && instant(filters.toExclusive) && Date.parse(filters.from) >= Date.parse(filters.toExclusive)))
}

export function isWorkflowSupportingRecord(value: unknown): value is WorkflowSupportingRecord {
  return fields(value, 'rowRef kind events outcomeCode dueAt durationHours contribution') &&
    typeof value.rowRef === 'string' && /^wcr-[\da-f]{32}$/.test(value.rowRef) && oneOf(value.kind, recordKinds) &&
    (value.events === undefined || (Array.isArray(value.events) && value.events.every((event: unknown) =>
      fields(event, 'code at') && recordCode(event.code) && instant(event.at)))) &&
    (value.outcomeCode === undefined || recordCode(value.outcomeCode)) &&
    (value.dueAt === undefined || instant(value.dueAt)) &&
    (value.durationHours === undefined || number(value.durationHours)) &&
    (value.contribution === undefined || oneOf(value.contribution, ['numerator', 'denominator-only', 'excluded']))
}

export function readWorkflowRecordsResponse(value: unknown, request: WorkflowRecordRequest): WorkflowRecordResult | null {
  if (!fields(value, 'kind selection coverage projectionCoverage authorizedTotal rows nextCursor')) return null
  if (value.kind === 'unavailable' && Object.keys(value).length === 1) return { kind: 'unavailable' }
  if (!oneOf(value.kind, ['available', 'partial', 'empty']) || !isWorkflowRecordSelection(value.selection) ||
    workflowRecordSelectionKey(value.selection) !== workflowRecordSelectionKey(request.selection) ||
    !coverage(value.coverage) ||
    !oneOf(value.projectionCoverage, ['full-group', 'authorized-subset', 'demo-sample']) ||
    !Array.isArray(value.rows) || !value.rows.every(isWorkflowSupportingRecord) ||
    new Set(value.rows.map(({ rowRef }) => rowRef)).size !== value.rows.length ||
    value.rows.length > (request.pageSize ?? workflowRecordPageLimit) ||
    !count(value.authorizedTotal) || value.authorizedTotal < value.rows.length ||
    (value.nextCursor !== null && (!text(value.nextCursor) || value.nextCursor.length > 200 ||
      value.nextCursor === request.cursor || value.rows.length === 0 || value.authorizedTotal <= value.rows.length)) ||
    ((value.kind === 'empty') !== (value.authorizedTotal === 0)) ||
    (value.kind !== 'empty' && value.rows.length === 0) ||
    (value.kind !== 'empty' && ((value.kind === 'available') !== (value.projectionCoverage === 'full-group')))) return null
  return value as WorkflowRecordResult
}

const dayMs = 86_400_000
const availability = ['available', 'partial', 'missing', 'not-applicable', 'empty-eligible-population']
const freshness = ['current', 'stale', 'unknown']
const severity = ['normal', 'warning', 'critical', 'unknown', 'undefined']
const dimensions = ['city', 'channel', 'category']

function measure(value: unknown, check: (input: unknown) => boolean): value is Fields {
  if (!fields(value, 'availability value freshness') || !oneOf(value.availability, availability) ||
    (value.freshness !== undefined && !oneOf(value.freshness, freshness))) return false
  if (value.value === null) return value.availability !== 'available'
  return oneOf(value.availability, ['available', 'partial']) && check(value.value)
}

function coverage(value: unknown) {
  return fields(value, 'status reasonCodes') &&
    oneOf(value.status, ['complete', 'partial', 'unknown', 'not-applicable']) && strings(value.reasonCodes)
}

function term(values: Fields, key: unknown): Fields | undefined {
  return text(key) && Object.hasOwn(values, key) && record(values[key]) ? values[key] : undefined
}

function period(value: unknown, pin: SnapshotIdentity): value is Fields {
  if (!record(value) || !text(value.basis)) return false
  if (value.kind === 'as-of') {
    return fields(value, 'kind at boundary basis') && instant(value.at) &&
      oneOf(value.boundary, ['inclusive', 'exclusive']) &&
      (value.boundary === 'inclusive' ? Date.parse(value.at) < Date.parse(pin.eventCutoffExclusive)
        : Date.parse(value.at) <= Date.parse(pin.eventCutoffExclusive))
  }
  if (!fields(value, 'kind startDate endDate basis') || !isObservationDate(value.startDate) ||
    !isObservationDate(value.endDate) || value.endDate > pin.observationDate) return false
  const days = (Date.parse(value.endDate) - Date.parse(value.startDate)) / dayMs
  switch (value.kind) {
    case 'day': return days === 0
    case 'rolling-seven-days': return days === 6
    case 'rolling-thirty-days': return days === 29
    case 'month-to-date': return days >= 0 && days < 31
    default: return false
  }
}

function population(value: unknown, pin: SnapshotIdentity) {
  if (!(fields(value, 'scopeId period grain coverage groups') && text(value.scopeId) && period(value.period, pin) &&
    oneOf(value.grain, ['order', 'order-event', 'ticket', 'ticket-event', 'lead', 'opportunity', 'aggregate-input']) &&
    coverage(value.coverage) && record(value.groups) && Object.values(value.groups).every((group) => measure(group, count)))) {
    return false
  }
  const open = term(value.groups, 'open')?.value
  const overdue = term(value.groups, 'overdue')?.value
  return !count(open) || !count(overdue) || overdue <= open
}

function definition(value: unknown) {
  if (!fields(value, 'kind label unit precision direction rule') || !text(value.label) ||
    !oneOf(value.kind, ['official', 'supplementary']) ||
    !oneOf(value.unit, ['percent', 'hours', 'days', 'count', 'thousand-toman', 'million-toman']) ||
    !count(value.precision) || value.precision > 12 || !record(value.rule)) return false
  const { direction, rule } = value
  if (direction !== undefined && !oneOf(direction, ['higher-is-better', 'lower-is-better'])) return false
  if (rule.kind === 'informational') return fields(rule, 'kind')
  if (!text(direction)) return false
  switch (rule.kind) {
    case 'target-only': return value.kind === 'supplementary' && fields(rule, 'kind target') && number(rule.target)
    case 'weekday-baseline': return value.kind === 'official' && fields(rule, 'kind adverseDeviationPercent') &&
      number(rule.adverseDeviationPercent)
    case 'threshold':
      if (value.kind !== 'official' || !fields(rule, 'kind target warning critical') ||
        !number(rule.target) || !number(rule.warning) || !number(rule.critical)) return false
      return direction === 'higher-is-better' ? rule.critical <= rule.warning && rule.warning <= rule.target
        : rule.critical >= rule.warning && rule.warning >= rule.target
    default: return false
  }
}

function evaluation(value: unknown, rule: Fields, observation: Fields) {
  if (!fields(value, 'severity targetDeviation baseline') || !oneOf(value.severity, severity) ||
    (observation.value === null && !oneOf(value.severity, ['unknown', 'undefined']))) return false
  if (rule.kind === 'informational') {
    return value.severity === 'undefined' && value.targetDeviation === undefined && value.baseline === undefined
  }
  if (rule.kind === 'weekday-baseline') {
    return (value.baseline === null || number(value.baseline)) && value.targetDeviation === undefined &&
      value.severity !== 'critical' && (value.baseline ? true : value.severity === 'unknown')
  }
  if (value.baseline !== undefined || value.severity === 'undefined' ||
    (rule.kind === 'target-only' && value.severity === 'critical')) return false
  if (value.targetDeviation === undefined) return value.severity === 'unknown'
  const deviation = value.targetDeviation
  return fields(deviation, 'difference relation') && finite(deviation.difference) &&
    oneOf(deviation.relation, ['above', 'at', 'below']) && number(observation.value)
}

function dimension(value: unknown) {
  return fields(value, 'key value') && oneOf(value.key, dimensions) && text(value.value)
}

function metric(value: unknown, definitions: Fields, populations: Fields) {
  if (!fields(value, 'metricId populationId dimension contributingGroupId reading evaluation') ||
    (value.dimension !== undefined && !dimension(value.dimension)) || !record(value.reading)) return false
  const metadata = term(definitions, value.metricId)
  const cohort = term(populations, value.populationId)
  if (!metadata || !record(metadata.rule) || !cohort || !record(cohort.groups)) return false
  const { groups } = cohort
  if (value.contributingGroupId !== undefined && !term(groups, value.contributingGroupId)) return false
  const reading = value.reading
  if (reading.kind === 'count') {
    const group = term(groups, reading.groupId)
    return fields(reading, 'kind groupId') && metadata.unit === 'count' && !!group &&
      evaluation(value.evaluation, metadata.rule, group)
  }
  if (reading.kind !== 'scalar' || !fields(reading, 'kind observation numeratorGroupId denominatorGroupId inputs') ||
    !measure(reading.observation, number) || !evaluation(value.evaluation, metadata.rule, reading.observation)) return false
  if (metadata.kind === 'official' && number(reading.observation.value) && count(metadata.precision) &&
    Math.abs(reading.observation.value - Number(reading.observation.value.toFixed(metadata.precision))) > 1e-10) return false
  if (reading.inputs !== undefined) {
    return Array.isArray(reading.inputs) && reading.inputs.length === 2 &&
      reading.inputs.every((input: unknown, index: number) => {
        if (!fields(input, 'populationId groupId role') || input.role !== (index === 0 ? 'numerator' : 'denominator')) {
          return false
        }
        const source = term(populations, input.populationId)
        return !!source && record(source.groups) && !!term(source.groups, input.groupId)
      }) && reading.numeratorGroupId === undefined && reading.denominatorGroupId === undefined
  }
  if (reading.numeratorGroupId === undefined && reading.denominatorGroupId === undefined) return true
  const numerator = term(groups, reading.numeratorGroupId)
  const denominator = term(groups, reading.denominatorGroupId)
  if (!numerator || !denominator || metadata.unit !== 'percent' || !count(metadata.precision)) return false
  if (reading.observation.availability === 'empty-eligible-population') return denominator.value === 0
  if (count(numerator.value) && count(denominator.value) && numerator.value > denominator.value) return false
  const percentage = reading.observation.value
  if (!number(percentage)) return true
  if (percentage > 100 || denominator.value === 0) return false
  if (!count(numerator.value) || !count(denominator.value)) return true
  const expected = 100 * numerator.value / denominator.value
  const tolerance = 0.5 * 10 ** -metadata.precision
  return Math.abs(percentage - expected) <= tolerance + 1e-10
}

function ownership(value: unknown) {
  if (!record(value)) return false
  return value.kind === 'assigned'
    ? fields(value, 'kind scopeId role') && text(value.scopeId) && text(value.role)
    : fields(value, 'kind reason candidateScopeIds') && value.kind === 'unresolved' &&
      value.reason === 'first-contact-ownership' && strings(value.candidateScopeIds)
}

function deadline(value: unknown) {
  if (!record(value)) return false
  return value.kind === 'fixed-hours'
    ? fields(value, 'kind hours') && number(value.hours) && value.hours > 0
    : fields(value, 'kind') && oneOf(value.kind, ['order-promise', 'none'])
}

function signals(value: unknown) {
  return value === undefined || measure(value, (items) => Array.isArray(items) && items.every((item: unknown) =>
    fields(item, 'id lifecycle') && text(item.id) && oneOf(item.lifecycle, ['new', 'ongoing', 'escalated'])))
}

function evidenceRefs(value: unknown, eligibleRows: Set<string>) {
  return Array.isArray(value) && new Set(value).size === value.length &&
    value.every((ref: unknown) => text(ref) && eligibleRows.has(ref))
}

function bottlenecks(value: unknown, pin: SnapshotIdentity, eligibleRows: Set<string>) {
  if (!Array.isArray(value) || value.length !== 1) return false
  const [item]: unknown[] = value
  if (!fields(item, 'scope outcome period coverage reasonCodes evidenceRefs conditions') ||
    !fields(item.scope, 'kind') || item.scope.kind !== 'stage' ||
    !oneOf(item.outcome, ['detected', 'not-detected', 'unknown', 'not-applicable']) ||
    !coverage(item.coverage) || !strings(item.reasonCodes) || !evidenceRefs(item.evidenceRefs, eligibleRows) ||
    !fields(item.conditions, 'slow hasOverdue')) return false
  const { slow, hasOverdue } = item.conditions
  return (slow === null || typeof slow === 'boolean') && (hasOverdue === null || typeof hasOverdue === 'boolean') &&
    (item.outcome === 'not-applicable' ? item.period === null && slow === null && hasOverdue === null
      : period(item.period, pin))
}

function stage(value: unknown, stageId: string, pin: SnapshotIdentity, definitions: Fields, results: Fields,
  populations: Fields, reachableResults: Set<string>) {
  if (!fields(value, 'id label fromEvent toEvent participation applicability ownership availability freshness health ' +
    'bottlenecks deadline rows recordSelections signals') || value.id !== stageId ||
    !text(value.label) || !text(value.fromEvent) || !text(value.toEvent) ||
    !oneOf(value.participation, ['required', 'optional', 'bypassable']) ||
    !oneOf(value.applicability, ['applicable', 'not-applicable', 'unknown']) || !ownership(value.ownership) ||
    !oneOf(value.availability, availability) || (value.freshness !== undefined && !oneOf(value.freshness, freshness)) ||
    !fields(value.health, 'severity reasonCodes evidenceRefs') || !oneOf(value.health.severity, severity) ||
    !strings(value.health.reasonCodes) || !deadline(value.deadline) ||
    !signals(value.signals) || !Array.isArray(value.rows) || !Array.isArray(value.recordSelections)) return false
  const rowIds = new Set<string>()
  const evaluationRows = new Set<string>()
  const rowsValid = value.rows.length > 0 && value.rows.every((row: unknown) => {
    if (!fields(row, 'resultId relation') || !text(row.resultId) || rowIds.has(row.resultId) ||
      !oneOf(row.relation, ['direct', 'contextual', 'supplementary'])) return false
    const result = term(results, row.resultId)
    const metadata = result && term(definitions, result.metricId)
    if (!metadata || (row.relation === 'supplementary') !== (metadata.kind === 'supplementary')) return false
    if (row.relation === 'supplementary' &&
      (!text(result.populationId) || !result.populationId.startsWith(stageId + ':'))) return false
    rowIds.add(row.resultId)
    if (row.relation !== 'contextual' && result.dimension === undefined) evaluationRows.add(row.resultId)
    reachableResults.add(row.resultId)
    return true
  })
  if (!rowsValid || !evidenceRefs(value.health.evidenceRefs, evaluationRows) ||
    !bottlenecks(value.bottlenecks, pin, evaluationRows)) return false
  const selections = new Set<string>()
  return value.recordSelections.every((selection: unknown) => {
    if (!fields(selection, 'resultId groupId projectionId filterKeys sortKeys') || !text(selection.projectionId) ||
      !text(selection.resultId) || !text(selection.groupId) || !rowIds.has(selection.resultId) ||
      !Array.isArray(selection.filterKeys) ||
      !selection.filterKeys.every((key: unknown) => oneOf(key, recordFilterKeys)) ||
      !Array.isArray(selection.sortKeys) ||
      !selection.sortKeys.every((key: unknown) => oneOf(key, recordSortKeys))) return false
    const result = term(results, selection.resultId)
    const cohort = result && term(populations, result.populationId)
    const key = JSON.stringify([selection.resultId, selection.groupId])
    if (!cohort || cohort.grain === 'aggregate-input' || !record(cohort.groups) ||
      !term(cohort.groups, selection.groupId) || selections.has(key)) return false
    selections.add(key)
    return true
  })
}

function workflow(value: unknown, id: WorkflowId, pin: SnapshotIdentity, definitions: Fields, results: Fields,
  populations: Fields, reachableResults: Set<string>) {
  if (!fields(value, 'id label scopeIds ownership availability freshness kpiResultId bottleneckSummary stages signals') ||
    value.id !== id || !text(value.label) || !ownership(value.ownership) || !strings(value.scopeIds) ||
    !oneOf(value.availability, availability) || (value.freshness !== undefined && !oneOf(value.freshness, freshness)) ||
    !text(value.kpiResultId) || !signals(value.signals)) return false
  const result = term(results, value.kpiResultId)
  const metadata = result && term(definitions, result.metricId)
  const cohort = result && term(populations, result.populationId)
  if (!result || result.metricId !== workflowKpiIds[id] || metadata?.unit !== 'percent' ||
    metadata.kind !== 'official' || !record(metadata.rule) || metadata.rule.kind !== 'threshold' ||
    !record(result.reading) || result.reading.kind !== 'scalar' ||
    !cohort || !record(cohort.period) || cohort.period.kind !== (id === 'WF3' ? 'rolling-seven-days' : 'day') ||
    cohort.period.endDate !== pin.observationDate) return false
  reachableResults.add(value.kpiResultId)
  const summary = value.bottleneckSummary
  const ids = workflowStageIds[id]
  if (!fields(summary, 'count assessedStages applicableStages policyVersion') || !count(summary.assessedStages) ||
    !count(summary.applicableStages) || summary.assessedStages > summary.applicableStages ||
    summary.applicableStages > ids.length || !measure(summary.count, count) ||
    (summary.policyVersion !== undefined && !text(summary.policyVersion)) ||
    (count(summary.count.value) && (!summary.policyVersion || summary.count.value > summary.assessedStages ||
      (summary.count.availability === 'available' && summary.assessedStages !== summary.applicableStages)))) return false
  const { stages } = value
  return Array.isArray(stages) && stages.length === ids.length &&
    ids.every((id, index) => stage(stages[index], id, pin, definitions, results, populations, reachableResults))
}

function snapshot(value: unknown): value is SnapshotIdentity {
  if (!fields(value, 'id observationDate eventCutoffExclusive sourceArrivalCutoff revision publishedAt') ||
    !text(value.id) || !isObservationDate(value.observationDate) || !instant(value.eventCutoffExclusive) ||
    !oneOf(value.revision, ['original', 'restated']) ||
    (value.publishedAt !== undefined && !instant(value.publishedAt))) return false
  const cutoff = value.sourceArrivalCutoff
  if (fields(cutoff, 'kind at') && cutoff.kind === 'instant') return instant(cutoff.at)
  return fields(cutoff, 'kind throughDate') && cutoff.kind === 'dataset-drop' &&
    isObservationDate(cutoff.throughDate) && cutoff.throughDate >= value.observationDate &&
    (cutoff.throughDate === value.observationDate) === (value.revision === 'original') &&
    Date.parse(value.eventCutoffExclusive.slice(0, 10)) - Date.parse(value.observationDate) === dayMs
}

function provenance(value: unknown) {
  if (!record(value)) return false
  if (value.kind === 'backend') return fields(value, 'kind')
  if (value.kind === 'synthetic') {
    return fields(value, 'kind scenario baseSnapshotId') && text(value.scenario) && text(value.baseSnapshotId)
  }
  return value.kind === 'dataset' && fields(value, 'kind source inputsSha256') && text(value.source) &&
    text(value.inputsSha256) && /^[0-9a-f]{64}$/.test(value.inputsSha256)
}

export function isWorkflowSnapshot(value: unknown): value is WorkflowSnapshot {
  if (!fields(value, 'snapshot provenance versions organizationScopeId freshness definitions populations results workflows') ||
    !snapshot(value.snapshot) || !text(value.organizationScopeId) || !oneOf(value.freshness, freshness) ||
    !provenance(value.provenance) || !fields(value.versions, 'configuration organization evaluation') ||
    !text(value.versions.configuration) || !text(value.versions.organization) || !text(value.versions.evaluation) ||
    !record(value.definitions) || !record(value.populations) || !record(value.results) || !Array.isArray(value.workflows)) {
    return false
  }
  const { snapshot: pin, workflows, definitions, populations, results } = value
  const ids = Object.keys(workflowStageIds) as WorkflowId[]
  const reachableResults = new Set<string>()
  return Object.values(definitions).every(definition) && Object.values(populations).every((item) => population(item, pin)) &&
    Object.values(results).every((item) => metric(item, definitions, populations)) &&
    workflows.length === ids.length &&
    ids.every((id, index) => workflow(workflows[index], id, pin, definitions, results, populations, reachableResults)) &&
    reachableResults.size === Object.keys(results).length
}

function sameSnapshot(left: SnapshotIdentity, right: SnapshotIdentity) {
  if (left.id !== right.id || left.observationDate !== right.observationDate ||
    left.eventCutoffExclusive !== right.eventCutoffExclusive || left.revision !== right.revision ||
    left.publishedAt !== right.publishedAt) return false
  const a = left.sourceArrivalCutoff
  const b = right.sourceArrivalCutoff
  return a.kind === 'instant' ? b.kind === 'instant' && a.at === b.at
    : b.kind === 'dataset-drop' && a.throughDate === b.throughDate
}

export function readWorkflowResponse(value: unknown): WorkflowRead | null {
  if (!fields(value, 'selection availableSnapshots') || !isWorkflowSnapshot(value.selection) ||
    !Array.isArray(value.availableSnapshots) || !value.availableSnapshots.every(snapshot)) return null
  const dates: SnapshotIdentity[] = value.availableSnapshots
  const selected = value.selection.snapshot
  if (new Set(dates.map(({ id }) => id)).size !== dates.length ||
    !dates.some((entry) => sameSnapshot(entry, selected))) return null
  return { selection: value.selection, availableSnapshots: dates }
}
