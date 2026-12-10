import type { SnapshotIdentity, Workflow, WorkflowId, WorkflowReadRequest, WorkflowStageId } from './workflow-control-model'

const initialStage = { WF1: 'WF1.2', WF2: 'WF2.1', WF3: 'WF3.2' } satisfies Record<WorkflowId, WorkflowStageId>

export function selectedStage(workflow: Workflow, preferred?: WorkflowStageId) {
  return workflow.stages.find(({ id }) => id === preferred)
    ?? workflow.stages.find(({ id }) => id === initialStage[workflow.id])
    ?? workflow.stages[0]
}

export function requestForObservationDate(snapshots: readonly SnapshotIdentity[], observationDate: string): WorkflowReadRequest | null {
  // The adapter returns the preferred revision first for each observation date.
  const snapshot = snapshots.find((item) => item.observationDate === observationDate)
  return snapshot ? { observationDate, snapshotId: snapshot.id } : null
}

export function requestForSnapshot(snapshots: readonly SnapshotIdentity[], id: string): WorkflowReadRequest | null {
  const snapshot = snapshots.find(item => item.id === id)
  return snapshot ? { observationDate: snapshot.observationDate, snapshotId: snapshot.id } : null
}

export function stageTabIndex(key: string, index: number, count: number): number | null {
  switch (key) {
    case 'ArrowLeft': return (index + 1) % count
    case 'ArrowRight': return (index + count - 1) % count
    case 'Home': return 0
    case 'End': return count - 1
    default: return null
  }
}
