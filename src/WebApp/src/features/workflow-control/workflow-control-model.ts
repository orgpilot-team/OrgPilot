export const workflowStageIds = {
  WF1: ['WF1.1', 'WF1.2', 'WF1.3', 'WF1.4', 'WF1.5'],
  WF2: ['WF2.1', 'WF2.2', 'WF2.3'],
  WF3: ['WF3.1', 'WF3.2', 'WF3.3', 'WF3.4'],
} as const

export const workflowKpiIds = { WF1: 'K_WF1_SLA', WF2: 'K_WF2_SLA', WF3: 'K_WF3_SLA_7D' } as const
export type WorkflowId = keyof typeof workflowStageIds
export type WorkflowStageId = (typeof workflowStageIds)[WorkflowId][number]
export type Severity = 'normal' | 'warning' | 'critical' | 'unknown' | 'undefined'
export type DataAvailability = 'available' | 'partial' | 'missing' | 'not-applicable' | 'empty-eligible-population'
export type Freshness = 'current' | 'stale' | 'unknown'

export type Measure<T> = (
  | { availability: 'available'; value: T }
  | { availability: 'partial'; value: T | null }
  | { availability: Exclude<DataAvailability, 'available' | 'partial'>; value: null }
) & { freshness?: Freshness }

export type CalculationWindow = {
  kind: 'day' | 'rolling-seven-days' | 'rolling-thirty-days' | 'month-to-date'
  startDate: string
  endDate: string
  basis: string
}

export type ObservationPeriod = CalculationWindow | {
  kind: 'as-of'
  at: string
  boundary: 'inclusive' | 'exclusive'
  basis: string
}

export type SnapshotIdentity = {
  id: string
  observationDate: string
  eventCutoffExclusive: string
  sourceArrivalCutoff: { kind: 'dataset-drop'; throughDate: string } | { kind: 'instant'; at: string }
  revision: 'original' | 'restated'
  publishedAt?: string
}

export type SnapshotProvenance =
  | { kind: 'dataset'; source: string; inputsSha256: string }
  | { kind: 'synthetic'; scenario: string; baseSnapshotId: string }
  | { kind: 'backend' }

export type Ownership =
  | { kind: 'assigned'; scopeId: string; role: string }
  | { kind: 'unresolved'; reason: 'first-contact-ownership'; candidateScopeIds: readonly string[] }

export type Coverage = {
  status: 'complete' | 'partial' | 'unknown' | 'not-applicable'
  reasonCodes: readonly string[]
}

export type RecordKind = 'order' | 'order-event' | 'ticket' | 'ticket-event' | 'lead' | 'opportunity'
export type Population = {
  scopeId: string
  period: ObservationPeriod
  grain: RecordKind | 'aggregate-input'
  coverage: Coverage
  groups: Readonly<Record<string, Measure<number>>>
}

type Direction = 'higher-is-better' | 'lower-is-better'
export type MetricDefinition = {
  kind: 'official' | 'supplementary'
  label: string
  unit: 'percent' | 'hours' | 'days' | 'count' | 'thousand-toman' | 'million-toman'
  precision: number
  direction?: Direction
  rule:
    | { kind: 'threshold'; target: number; warning: number; critical: number }
    | { kind: 'weekday-baseline'; adverseDeviationPercent: number }
    | { kind: 'target-only'; target: number }
    | { kind: 'informational' }
}

export type MetricResult = {
  metricId: string
  populationId: string
  dimension?: { key: 'city' | 'channel' | 'category'; value: string }
  contributingGroupId?: string
  reading:
    | { kind: 'count'; groupId: string }
    | {
        kind: 'scalar'
        observation: Measure<number>
        numeratorGroupId?: string
        denominatorGroupId?: string
        inputs?: readonly { populationId: string; groupId: string; role: 'numerator' | 'denominator' }[]
      }
  evaluation: {
    severity: Severity
    targetDeviation?: { difference: number; relation: 'above' | 'at' | 'below' }
    baseline?: number | null
  }
}

export type BottleneckAssessment = {
  scope: { kind: 'stage' } | { kind: 'dimension'; key: 'city' | 'channel' | 'category'; value: string }
  outcome: 'no-evidence-in-window' | 'observed-disruption' | 'suspected' | 'strongly-supported' |
    'insufficient-evidence' | 'not-applicable'
  period: ObservationPeriod | null
  coverage: Coverage
  reasonCodes: readonly string[]
  evidenceRefs?: readonly string[]
}

export type SignalReference = { id: string; lifecycle: 'new' | 'ongoing' | 'escalated' }
export type MetricRow = { resultId: string; relation: 'direct' | 'contextual' | 'supplementary' }

export type WorkflowStage = {
  id: WorkflowStageId
  label: string
  fromEvent: string
  toEvent: string
  participation: 'required' | 'optional' | 'bypassable'
  applicability: 'applicable' | 'not-applicable' | 'unknown'
  ownership: Ownership
  availability: DataAvailability
  freshness?: Freshness
  health: { severity: Severity; reasonCodes: readonly string[] }
  bottlenecks: readonly BottleneckAssessment[]
  deadline: { kind: 'fixed-hours'; hours: number } | { kind: 'order-promise' } | { kind: 'none' }
  rows: readonly MetricRow[]
  recordSelections: readonly {
    resultId: string
    groupId: string
    projectionId: string
    filterKeys: readonly WorkflowRecordFilterKey[]
    sortKeys: readonly WorkflowRecordSortKey[]
  }[]
  signals?: Measure<readonly SignalReference[]>
}

export type Workflow = {
  id: WorkflowId
  label: string
  scopeIds: readonly string[]
  ownership: Ownership
  availability: DataAvailability
  freshness?: Freshness
  kpiResultId: string
  bottleneckSummary: { count: Measure<number>; assessedStages: number; applicableStages: number; policyVersion?: string }
  stages: readonly WorkflowStage[]
  signals?: Measure<readonly SignalReference[]>
}

export type WorkflowSnapshot = {
  snapshot: SnapshotIdentity
  provenance: SnapshotProvenance
  versions: { configuration: string; organization: string; evaluation: string }
  organizationScopeId: string
  freshness: Freshness
  definitions: Readonly<Record<string, MetricDefinition>>
  populations: Readonly<Record<string, Population>>
  results: Readonly<Record<string, MetricResult>>
  workflows: readonly Workflow[]
}

export type WorkflowRead = {
  selection: WorkflowSnapshot
  availableSnapshots: readonly SnapshotIdentity[]
}

export type WorkflowReadRequest = { observationDate?: string; snapshotId?: string }

export type WorkflowReadResult =
  | { kind: 'available'; read: WorkflowRead }
  | { kind: 'unauthorized' | 'unauthenticated' | 'missing' | 'unavailable' | 'invalid' }

export type WorkflowRecordSelection = {
  snapshotId: string
  workflowId: WorkflowId
  stageId: WorkflowStageId
  resultId: string
  populationId: string
  groupId: string
}

export type WorkflowRecordFilterKey = 'event-code' | 'outcome-code' | 'business-time'
export type WorkflowRecordSortKey = 'business-time' | 'duration-hours' | 'row-ref'

export type WorkflowRecordRequest = {
  selection: WorkflowRecordSelection
  filters?: { eventCode?: string; outcomeCode?: string; from?: string; toExclusive?: string }
  sort?: { by: WorkflowRecordSortKey; direction: 'asc' | 'desc' }
  pageSize?: number
  cursor?: string
}

export type WorkflowSupportingRecord = {
  rowRef: string
  kind: RecordKind
  subjectRef?: string
  relatedOrderRef?: string
  events?: readonly { code: string; at: string }[]
  outcomeCode?: string
  categoryCode?: string
  cityCode?: string
  channelCode?: string
  dueAt?: string
  durationHours?: number
  ageHours?: number
  contribution?: 'numerator' | 'denominator-only' | 'excluded'
}

export type WorkflowRecordResult =
  | {
      kind: 'available' | 'empty' | 'partial'
      selection: WorkflowRecordSelection
      coverage: Coverage
      projectionCoverage: 'full-group' | 'authorized-subset' | 'demo-sample'
      authorizedTotal: number | null
      rows: readonly WorkflowSupportingRecord[]
      nextCursor: string | null
    }
  | Exclude<WorkflowReadResult, { kind: 'available' }>
  | { kind: 'conflict' }

export interface WorkflowControlAdapter {
  read(request: WorkflowReadRequest, signal: AbortSignal): Promise<WorkflowReadResult>
  readRecords(request: WorkflowRecordRequest, signal: AbortSignal): Promise<WorkflowRecordResult>
}
