import { workflowStageIds } from './workflow-control-model.ts'
import type { SnapshotIdentity, WorkflowId, WorkflowRead, WorkflowSnapshot } from './workflow-control-model.ts'

type RecordValue = Record<string, unknown>

function record(value: unknown): value is RecordValue {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

function text(value: unknown): value is string {
  return typeof value === 'string' && value.trim().length > 0
}

function oneOf(value: unknown, options: readonly string[]) {
  return typeof value === 'string' && options.includes(value)
}

function number(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value) && value >= 0
}

function count(value: unknown): value is number {
  return number(value) && Number.isSafeInteger(value)
}

function percent(value: unknown): value is number {
  return number(value) && value <= 100
}

export function isObservationDate(value: unknown): value is string {
  return typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value) &&
    Number.isFinite(Date.parse(value)) && new Date(value).toISOString().slice(0, 10) === value
}

const dayMs = 86_400_000
const availability = ['available', 'partial', 'missing', 'not-applicable', 'empty-eligible-population']
const freshness = ['current', 'stale', 'unknown']
const severity = ['normal', 'warning', 'critical', 'unknown']

function measure(value: unknown, check: (input: unknown) => boolean): value is RecordValue {
  if (!record(value) || !oneOf(value.availability, availability) || !oneOf(value.freshness, freshness)) return false
  if (value.value === null) return value.availability !== 'available'
  return oneOf(value.availability, ['available', 'partial']) && check(value.value)
}

function sla(value: unknown, level: 'workflow' | 'stage') {
  if (!record(value) || !measure(value.percentage, percent) ||
    !measure(value.withinSla, count) || !measure(value.eligible, count)) return false
  const { percentage, withinSla, eligible } = value
  if (count(withinSla.value) && count(eligible.value) && withinSla.value > eligible.value) return false
  if (percentage.availability === 'empty-eligible-population') return eligible.value === 0
  if (!percent(percentage.value) || !count(eligible.value)) return true
  if (eligible.value === 0) return false
  if (!count(withinSla.value)) return true

  const expected = 100 * withinSla.value / eligible.value
  const difference = Math.abs(percentage.value - expected)
  const roundingNoise = Number.EPSILON * 100
  if (level === 'stage') return difference <= roundingNoise

  // Workflow SQL emits tenths. Floating-point operations can round a midpoint in either direction.
  const tenth = Math.round(percentage.value * 10) / 10
  return Math.abs(percentage.value - tenth) <= roundingNoise && difference <= 0.05 + roundingNoise
}

function kpi(value: unknown) {
  if (!record(value) || !text(value.id) || !oneOf(value.unit, ['percent', 'hours']) ||
    !oneOf(value.direction, ['higher-is-better', 'lower-is-better']) || !oneOf(value.severity, severity)) return false
  const check = value.unit === 'percent' ? percent : number
  if (!measure(value.value, check) || !check(value.target) || !check(value.warning) || !check(value.critical)) return false
  return value.direction === 'higher-is-better'
    ? value.critical <= value.warning && value.warning <= value.target
    : value.critical >= value.warning && value.warning >= value.target
}

function ownership(value: unknown) {
  return record(value) && (value.kind === 'assigned' ? text(value.scopeId) && text(value.managerId) :
    value.kind === 'unresolved' && value.reason === 'first-contact-ownership' &&
      Array.isArray(value.candidateScopeIds) && value.candidateScopeIds.length > 0 && value.candidateScopeIds.every(text))
}

function bottleneck(value: unknown) {
  if (!record(value)) return false
  if (value.kind === 'detected') return oneOf(value.reason, ['slowdown', 'overdue-backlog', 'both'])
  return value.kind === 'clear' || (value.kind === 'unassessed' &&
    oneOf(value.reason, ['insufficient-data', 'no-registered-assessment']))
}

function deadline(value: unknown) {
  return record(value) && (oneOf(value.kind, ['order-promise', 'none']) ||
    (value.kind === 'fixed-hours' && number(value.hours) && value.hours > 0))
}

function signals(value: unknown) {
  return measure(value, (items) => Array.isArray(items) && items.every((item: unknown) =>
    record(item) && text(item.id) && oneOf(item.lifecycle, ['new', 'ongoing', 'escalated'])))
}

function backlog(open: unknown, overdue: unknown) {
  if (!measure(open, count) || !measure(overdue, count)) return false
  return !count(open.value) || !count(overdue.value) || overdue.value <= open.value
}

function stage(value: unknown, stageId: string, observation: string) {
  return record(value) && value.id === stageId && text(value.label) && text(value.fromEvent) && text(value.toEvent) &&
    value.completionDate === observation && value.backlogAsOfDate === observation &&
    oneOf(value.participation, ['required', 'optional', 'bypassable']) &&
    oneOf(value.applicability, ['applicable', 'not-applicable', 'unknown']) && ownership(value.ownership) &&
    oneOf(value.availability, availability) && oneOf(value.freshness, freshness) && oneOf(value.severity, severity) &&
    bottleneck(value.bottleneck) && deadline(value.deadline) &&
    (value.medianTargetHours === null || number(value.medianTargetHours)) && measure(value.medianHours, number) &&
    measure(value.completed, count) && measure(value.abandoned, count) && backlog(value.open, value.overdue) &&
    sla(value.sla, 'stage') && Array.isArray(value.relatedMetrics) && value.relatedMetrics.every(kpi) && signals(value.signals)
}

function workflow(value: unknown, workflowId: WorkflowId, observation: string) {
  if (!record(value) || value.id !== workflowId || !text(value.label) || !ownership(value.ownership) ||
    !Array.isArray(value.scopeIds) || !value.scopeIds.length || !value.scopeIds.every(text) ||
    !oneOf(value.availability, availability) || !oneOf(value.freshness, freshness) ||
    !oneOf(value.severity, severity) || !kpi(value.kpi) || !sla(value.sla, 'workflow') ||
    !measure(value.bottleneckCount, count) || !signals(value.signals)) return false
  const { window, stages } = value
  const sevenDays = workflowId === 'WF3'
  if (!record(window) || window.kind !== (sevenDays ? 'rolling-seven-days' : 'day') ||
    window.endDate !== observation || !isObservationDate(window.startDate) ||
    Date.parse(observation) - Date.parse(window.startDate) !== (sevenDays ? 6 : 0) * dayMs) return false
  const ids = workflowStageIds[workflowId]
  return Array.isArray(stages) && stages.length === ids.length &&
    ids.every((id, index) => stage(stages[index], id, observation))
}

function snapshot(value: unknown): value is SnapshotIdentity {
  return record(value) && text(value.id) && isObservationDate(value.observationDate) &&
    isObservationDate(value.dataCutoff) && value.observationDate <= value.dataCutoff &&
    isObservationDate(value.revisionMorning) && Date.parse(value.revisionMorning) - Date.parse(value.dataCutoff) === dayMs
}

function provenance(value: unknown) {
  if (!record(value)) return false
  if (value.kind === 'backend') return text(value.organizationVersion) && text(value.policyVersion)
  if (!text(value.stageSeverityPolicy)) return false
  if (value.kind === 'synthetic') return text(value.scenario) && text(value.baseSnapshotId)
  return value.kind === 'dataset' && text(value.source) &&
    [value.inputsSha256, value.configurationSha256].every((hash) => text(hash) && /^[0-9a-f]{64}$/.test(hash))
}

export function isWorkflowSnapshot(value: unknown): value is WorkflowSnapshot {
  if (!record(value) || !snapshot(value.snapshot) || !text(value.organizationScopeId) ||
    !provenance(value.provenance) || !Array.isArray(value.workflows)) return false
  const { snapshot: { observationDate }, workflows } = value
  const ids = Object.keys(workflowStageIds) as WorkflowId[]
  return workflows.length === ids.length && ids.every((id, index) => workflow(workflows[index], id, observationDate))
}

export function readWorkflowResponse(value: unknown): WorkflowRead | null {
  if (!record(value) || !isWorkflowSnapshot(value.selection) || !Array.isArray(value.availableSnapshots) ||
    !value.availableSnapshots.every(snapshot)) return null
  const dates: SnapshotIdentity[] = value.availableSnapshots
  const selected = value.selection.snapshot
  if (new Set(dates.map(({ id }) => id)).size !== dates.length ||
    !dates.some(({ id, observationDate, dataCutoff, revisionMorning }) => id === selected.id &&
      observationDate === selected.observationDate && dataCutoff === selected.dataCutoff &&
      revisionMorning === selected.revisionMorning)) return null
  return { selection: value.selection, availableSnapshots: dates }
}
