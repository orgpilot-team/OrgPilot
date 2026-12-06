export const workflowStageIds = {
  WF1: ['WF1.1', 'WF1.2', 'WF1.3', 'WF1.4', 'WF1.5'],
  WF2: ['WF2.1', 'WF2.2', 'WF2.3'],
  WF3: ['WF3.1', 'WF3.2', 'WF3.3', 'WF3.4'],
} as const

export type WorkflowId = keyof typeof workflowStageIds
export type WorkflowStageId = (typeof workflowStageIds)[WorkflowId][number]
export type Severity = 'normal' | 'warning' | 'critical' | 'unknown'
export type DataAvailability = 'available' | 'partial' | 'missing' | 'not-applicable' | 'empty-eligible-population'
export type Freshness = 'current' | 'stale' | 'unknown'
export type SignalLifecycle = 'new' | 'ongoing' | 'escalated'

export type Measure<T> = (
  | { availability: 'available' | 'partial'; value: T }
  | { availability: Exclude<DataAvailability, 'available'>; value: null }
) & { freshness: Freshness }

export type CalculationWindow = {
  kind: 'day' | 'rolling-seven-days'
  startDate: string
  endDate: string
}

export type SnapshotIdentity = {
  id: string
  observationDate: string
  dataCutoff: string
  revisionMorning: string
}

export type SnapshotProvenance =
  | { kind: 'dataset'; source: string; inputsSha256: string; configurationSha256: string; stageSeverityPolicy: string }
  | { kind: 'synthetic'; scenario: string; baseSnapshotId: string; stageSeverityPolicy: string }
  | { kind: 'backend'; organizationVersion: string; policyVersion: string }

export type Ownership =
  | { kind: 'assigned'; scopeId: string; managerId: string }
  | { kind: 'unresolved'; reason: 'first-contact-ownership'; candidateScopeIds: readonly string[] }

type SlaObservation = {
  percentage: Measure<number>
  withinSla: Measure<number>
  eligible: Measure<number>
}

export type EvaluatedKpi = {
  id: string
  unit: 'percent' | 'hours'
  value: Measure<number>
  target: number
  warning: number
  critical: number
  direction: 'higher-is-better' | 'lower-is-better'
  severity: Severity
}

export type BottleneckAssessment =
  | { kind: 'detected'; reason: 'slowdown' | 'overdue-backlog' | 'both' }
  | { kind: 'clear' }
  | { kind: 'unassessed'; reason: 'insufficient-data' | 'no-registered-assessment' }

export type SignalReference = { id: string; lifecycle: SignalLifecycle }

export type WorkflowStage = {
  id: WorkflowStageId
  label: string
  fromEvent: string
  toEvent: string
  completionDate: string
  backlogAsOfDate: string
  participation: 'required' | 'optional' | 'bypassable'
  applicability: 'applicable' | 'not-applicable' | 'unknown'
  ownership: Ownership
  availability: DataAvailability
  freshness: Freshness
  severity: Severity
  bottleneck: BottleneckAssessment
  deadline: { kind: 'fixed-hours'; hours: number } | { kind: 'order-promise' } | { kind: 'none' }
  medianTargetHours: number | null
  medianHours: Measure<number>
  completed: Measure<number>
  open: Measure<number>
  overdue: Measure<number>
  abandoned: Measure<number>
  sla: SlaObservation
  relatedMetrics: readonly EvaluatedKpi[]
  signals: Measure<readonly SignalReference[]>
}

export type Workflow = {
  id: WorkflowId
  label: string
  window: CalculationWindow
  scopeIds: readonly string[]
  ownership: Ownership
  availability: DataAvailability
  freshness: Freshness
  severity: Severity
  kpi: EvaluatedKpi
  sla: SlaObservation
  bottleneckCount: Measure<number>
  stages: readonly WorkflowStage[]
  signals: Measure<readonly SignalReference[]>
}

export type WorkflowSnapshot = {
  snapshot: SnapshotIdentity
  provenance: SnapshotProvenance
  organizationScopeId: string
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

export interface WorkflowControlAdapter {
  read(request: WorkflowReadRequest, signal: AbortSignal): Promise<WorkflowReadResult>
}
