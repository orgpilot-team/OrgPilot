import type { DecisionTaskView, DecisionWorkItem } from '../../../shared/api/account-contract.ts'
import type { ActionStatus, ActionTrackingEntry } from '../components/action-tracking/ActionItem'

const taskStatuses = ['Scheduled', 'InProgress', 'Executed'] as const

function actionStatus(value: string): ActionStatus {
  if (value === 'Scheduled' || value === 'InProgress' || value === 'Executed') return value
  throw new Error('Unknown action status')
}

function mapTask(task: DecisionTaskView, decision: DecisionWorkItem): ActionTrackingEntry {
  const { parentDecision, prerequisite } = task
  const withheld = parentDecision.contentAvailability !== 'available'
  return {
    id: task.id, title: task.action, description: null, scope: task.scopeId, assignee: task.assigneeId,
    status: actionStatus(task.status), deadline: task.dueAt, overdue: task.overdue,
    waitingForPrerequisite: task.waitingForPrerequisite,
    decision: {
      id: parentDecision.id, withheld, title: withheld ? null : parentDecision.action,
      proposer: withheld ? null : decision.authorId ?? null,
      approver: withheld ? null : parentDecision.approverId,
    },
    prerequisiteVisibility: task.prerequisiteVisibility,
    prerequisite: task.prerequisiteVisibility === 'visible' && prerequisite ? {
      id: prerequisite.id, title: prerequisite.action, status: actionStatus(prerequisite.status),
      scope: prerequisite.scopeId, assignee: prerequisite.assigneeId, deadline: prerequisite.dueAt,
    } : undefined,
    history: task.history.map(({ actorId, recordedAt, update }) => ({
      id: update.commandId, actor: actorId, timestamp: recordedAt, status: actionStatus(taskStatuses[update.status]),
      executedAt: update.executedAt, evidenceRef: update.evidenceReference,
    })),
    executedAt: task.executedAt ?? undefined, evidenceRef: task.executionEvidenceRef ?? undefined,
  }
}

export function mapActions(decisions: readonly DecisionWorkItem[]) {
  return decisions.flatMap(decision => decision.tasks.map(task => mapTask(task, decision)))
}
