import { createHmac, randomBytes, timingSafeEqual } from 'node:crypto'
import type {
  WorkflowRecordRequest, WorkflowRecordResult, WorkflowRecordSelection, WorkflowRecordSortKey, WorkflowSnapshot,
  WorkflowStage, WorkflowSupportingRecord,
} from '../workflow-control-model.ts'
import {
  isWorkflowRecordSelection, isWorkflowSupportingRecord, workflowRecordSelectionKey,
} from '../workflow-control-validation.ts'

const specs = [
  {
    id: 'payment-failure', date: '2026-09-30', stage: 'WF1.1', result: 'K_SAL_PAYFAIL', group: 'failed-attempt',
    kind: 'order', events: ['created', 'payment_failed', 'paid', 'cancelled'], time: 'payment_failed',
    outcomes: ['failed-then-paid', 'cancelled-unpaid', 'continuation-unverified', 'other-observed-payment'],
    coverage: 'full-group', duration: false,
  },
  {
    id: 'late-picking', date: '2026-09-30', stage: 'WF1.2', result: 'WF1.2:daily:late', group: 'late',
    kind: 'order', events: ['paid', 'picked'], time: 'picked', outcomes: ['late'], coverage: 'full-group', duration: true,
  },
  {
    id: 'reopened-complaint', date: '2026-10-20', stage: 'WF2.3', result: 'WF2.3:reopened:reopened', group: 'reopened',
    kind: 'ticket', events: ['resolved', 'reopened'], time: 'reopened', outcomes: ['reopened'],
    coverage: 'demo-sample', duration: false,
  },
  {
    id: 'abandoned-lead', date: '2026-10-20', stage: 'WF3.2', result: 'WF3.2:closing:abandoned', group: 'abandoned',
    kind: 'lead', events: ['first_contact'], time: 'dueAt', outcomes: ['abandoned'], coverage: 'demo-sample', duration: false,
  },
] as const

type Projection = (typeof specs)[number]
type Population = {
  spec: Projection
  selection: WorkflowRecordSelection
  rows: readonly WorkflowSupportingRecord[]
}

function isObject(value: unknown): value is Record<string, unknown> {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
}

function businessTime(row: WorkflowSupportingRecord, projection: Projection): number {
  const at = projection.time === 'dueAt' ? row.dueAt : row.events?.find(({ code }) => code === projection.time)?.at
  return Date.parse(at ?? '')
}

function sortKeys(projection: Projection): readonly WorkflowRecordSortKey[] {
  return projection.duration ? ['business-time', 'row-ref', 'duration-hours'] : ['business-time', 'row-ref']
}

function recordMatchesProjection(input: unknown, spec: Projection, pin: WorkflowSnapshot): input is WorkflowSupportingRecord {
  if (!isWorkflowSupportingRecord(input) || input.kind !== spec.kind || !input.events?.length ||
    !(spec.outcomes as readonly string[]).includes(input.outcomeCode ?? '') ||
    (input.durationHours !== undefined) !== spec.duration ||
    (input.dueAt !== undefined) !== (spec.time === 'dueAt') ||
    input.contribution !== (spec.id === 'payment-failure' ? 'numerator' : undefined) ||
    new Set(input.events.map(({ code }) => code)).size !== input.events.length) return false

  const cutoff = Date.parse(pin.snapshot.eventCutoffExclusive)
  return businessTime(input, spec) < cutoff && input.events.every(({ code, at }) =>
    (spec.events as readonly string[]).includes(code) && Date.parse(at) < cutoff) &&
    (spec.id === 'payment-failure' ? input.events.some(({ code }) => code === 'created') :
      input.events.length === spec.events.length)
}

export function readSupportingFixture(input: unknown, snapshots: readonly WorkflowSnapshot[]): Population[] | null {
  if (!isObject(input) || Object.keys(input).length !== 1 ||
    !Array.isArray(input.populations) || input.populations.length !== specs.length) return null

  const populations: Population[] = []
  for (const spec of specs) {
    const data = input.populations.find((entry: unknown) => isObject(entry) && entry.projectionId === spec.id)
    if (!isObject(data) || Object.keys(data).length !== 5 || !isWorkflowRecordSelection(data.selection) ||
      data.projectionCoverage !== spec.coverage || !Array.isArray(data.rows)) return null

    const { selection, rows, aggregateCount } = data
    const pin = snapshots.find(({ snapshot }) => snapshot.id === selection.snapshotId)
    if (!pin || pin.provenance.kind !== 'dataset' || pin.snapshot.revision !== 'original' ||
      pin.snapshot.observationDate !== spec.date || selection.stageId !== spec.stage ||
      selection.resultId !== spec.result || selection.groupId !== spec.group) return null

    const group = selectedGroup(pin, selection)
    if (group?.availability !== 'available' || group.value !== aggregateCount ||
      !rows.every((row) => recordMatchesProjection(row, spec, pin)) ||
      new Set(rows.map(({ rowRef }) => rowRef)).size !== rows.length ||
      (spec.coverage === 'full-group' ? rows.length !== group.value : rows.length < 1 || rows.length >= group.value)) {
      return null
    }
    populations.push({ spec, selection, rows })
  }
  return populations
}

function selectedGroup(pin: WorkflowSnapshot, selection: WorkflowRecordSelection) {
  const { workflowId, stageId, resultId, populationId, groupId } = selection
  const stage = pin.workflows.find(({ id }) => id === workflowId)?.stages.find(({ id }) => id === stageId)
  if (!stage?.rows.some((row) => row.resultId === resultId) ||
    pin.results[resultId]?.populationId !== populationId) return undefined

  const groups = pin.populations[populationId]?.groups
  return groups && Object.hasOwn(groups, groupId) ? groups[groupId] : undefined
}

export function advertiseRecordSelections(pin: WorkflowSnapshot, populations: readonly Population[]): WorkflowSnapshot {
  const pinned = populations.filter(({ selection }) => selection.snapshotId === pin.snapshot.id)
  if (pinned.length === 0) return pin

  return {
    ...pin,
    workflows: pin.workflows.map((workflow) => ({
      ...workflow,
      stages: workflow.stages.map((stage): WorkflowStage => ({
        ...stage,
        recordSelections: pinned.filter(({ selection }) => selection.stageId === stage.id)
          .map(({ spec, selection }) => ({
            resultId: selection.resultId, groupId: selection.groupId, projectionId: spec.id,
            filterKeys: ['event-code', 'outcome-code', 'business-time'], sortKeys: sortKeys(spec),
          })),
      })),
    })),
  }
}

function compareReference(left: WorkflowSupportingRecord, right: WorkflowSupportingRecord) {
  return left.rowRef < right.rowRef ? -1 : Number(left.rowRef > right.rowRef)
}

export function createRecordReader() {
  const key = randomBytes(32)
  const sign = (binding: string, offset: string) => createHmac('sha256', key)
    .update(JSON.stringify([binding, offset])).digest()

  return function readRecords(
    request: WorkflowRecordRequest,
    snapshots: readonly WorkflowSnapshot[],
    populations: readonly Population[] | null,
    scopeId: string,
    accessKey: string,
  ): WorkflowRecordResult {
    const { selection, cursor, filters = {}, sort = { by: 'business-time', direction: 'asc' }, pageSize = 50 } = request
    const pin = snapshots.find(({ snapshot }) => snapshot.id === selection.snapshotId)
    if (!pin) return { kind: 'missing' }
    if (pin.organizationScopeId !== scopeId) return { kind: 'unauthorized' }
    if (!selectedGroup(pin, selection)) return { kind: 'invalid' }
    if (!populations) return { kind: 'unavailable' }

    const selectionKey = workflowRecordSelectionKey(selection)
    const population = populations.find((entry) => workflowRecordSelectionKey(entry.selection) === selectionKey)
    if (!population) return { kind: cursor === undefined ? 'unavailable' : 'conflict' }

    const { spec, rows } = population
    const { eventCode, outcomeCode, from, toExclusive } = filters
    if (!sortKeys(spec).includes(sort.by) ||
      (eventCode && !(spec.events as readonly string[]).includes(eventCode)) ||
      (outcomeCode && !(spec.outcomes as readonly string[]).includes(outcomeCode))) return { kind: 'invalid' }

    const start = from === undefined ? null : Date.parse(from)
    const end = toExclusive === undefined ? null : Date.parse(toExclusive)
    const binding = JSON.stringify([accessKey, selectionKey, sort.by, sort.direction, pageSize, eventCode, outcomeCode,
      start, end])
    let offset = 0
    if (cursor !== undefined) {
      const parts = /^(\d{1,6})\.([a-zA-Z0-9_-]{43})$/.exec(cursor)
      if (!parts) return { kind: 'conflict' }
      const expected = sign(binding, parts[1]).toString('base64url')
      if (!timingSafeEqual(Buffer.from(parts[2]), Buffer.from(expected))) return { kind: 'conflict' }
      offset = Number(parts[1])
    }

    const filtered = rows.filter((row) => (!eventCode || row.events?.some(({ code }) => code === eventCode)) &&
      (!outcomeCode || row.outcomeCode === outcomeCode) &&
      (start === null || businessTime(row, spec) >= start) && (end === null || businessTime(row, spec) < end))
    const direction = sort.direction === 'asc' ? 1 : -1
    filtered.sort((left, right) => {
      const primary = sort.by === 'row-ref' ? compareReference(left, right) :
        sort.by === 'duration-hours' ? left.durationHours! - right.durationHours! :
          businessTime(left, spec) - businessTime(right, spec)
      return direction * primary || compareReference(left, right)
    })

    const next = offset + pageSize
    const total = filtered.length
    const sample = spec.coverage === 'demo-sample'
    if (cursor !== undefined && offset >= total) return { kind: 'conflict' }
    return {
      kind: total === 0 ? 'empty' : sample ? 'partial' : 'available', selection,
      coverage: sample ? { status: 'partial', reasonCodes: ['limited-demo-sample'] } :
        { status: 'complete', reasonCodes: [] },
      projectionCoverage: spec.coverage, authorizedTotal: total,
      rows: filtered.slice(offset, next),
      nextCursor: next < total ? `${next}.${sign(binding, String(next)).toString('base64url')}` : null,
    }
  }
}
