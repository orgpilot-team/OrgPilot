import type { DecisionDetailsResponse, DecisionMetricCriterion, DecisionWorkItem } from '../../../shared/api/account-contract.ts'
import type { DecisionListEntry, DecisionStatus, DecisionWorklistEntry } from '../components/decision-worklist/DecisionItem'
import { formatHomeNumber } from '../home-format.ts'

export const comparisons = ['greaterThan', 'atLeast', 'lessThan', 'atMost'] as const
export type Comparison = typeof comparisons[number]
export const comparisonLabels: Record<Comparison, string> = {
  greaterThan: 'بیشتر از', atLeast: 'حداقل', lessThan: 'کمتر از', atMost: 'حداکثر',
}

const sourceLabels: Record<string, string> = { manual: 'دستی', document: 'سند', report: 'گزارش' }
const reviewLabels: Record<string, string> = { Confirm: 'تأیید', Edit: 'درخواست اصلاح', Reject: 'رد' }

function statusOf(status: string): DecisionStatus {
  if (status === 'Pending' || status === 'RevisionRequested' || status === 'Confirmed' || status === 'Rejected') return status
  throw new Error('Unknown decision status')
}

function condition(metric: DecisionMetricCriterion | undefined) {
  if (!metric) return null
  return `${comparisonLabels[comparisons[metric.comparison]]} ${formatHomeNumber(metric.value)} (${metric.entityId})`
}

export function mapDecision(item: DecisionWorkItem): DecisionListEntry {
  const withheld = item.action === null
  return {
    id: item.id, title: item.action ?? 'تصمیم با محتوای محدود', status: statusOf(item.status), withheld,
    scope: withheld ? null : item.affectedScopes?.join('، ') ?? null, proposer: withheld ? null : item.authorId ?? null,
    source: !withheld && item.sourceType ? sourceLabels[item.sourceType] ?? item.sourceType : null,
    deadline: withheld ? null : item.deadline, isAuthor: item.isAuthor,
  }
}

export function filterDecisions(decisions: readonly DecisionListEntry[], filter: 'all' | 'mine' | DecisionStatus) {
  if (filter === 'all') return decisions
  return decisions.filter(decision => filter === 'mine' ? decision.isAuthor : decision.status === filter)
}

export function mapDecisionDetails(value: DecisionDetailsResponse): DecisionWorklistEntry {
  const { decision } = value
  const withheld = value.contentAvailability === 'withheld'
  const source = !withheld && value.source.availability === 'available' ? value.source : undefined
  const card = mapDecision(withheld ? { ...decision, action: null } : decision)
  const criterion = withheld ? null : decision.criterion
  return {
    ...card,
    withheld,
    proposer: withheld ? null : value.authorDisplayName ?? value.authorId ?? card.proposer,
    source: source?.type ? sourceLabels[source.type] ?? source.type : card.source,
    createdOn: withheld ? undefined : value.createdAt ?? undefined,
    problem: source?.problemStatement ?? null, selectedOption: source?.selectedOptionId ?? null, rationale: source?.rationale ?? null,
    impact: { estimate: source?.expectedImpact ?? null, cost: source?.cost ?? null,
      risks: source?.risk ?? null, confidence: source?.confidence ?? null },
    execution: {
      owner: [...new Set(decision.tasks.map(task => task.assigneeId))].join('، ') || null,
      targetKpi: criterion?.target.kpiId ?? null,
      targetCondition: condition(criterion?.target),
      guardrail: criterion ? `${criterion.guardrail.kpiId} · ${condition(criterion.guardrail)}` : null,
      measurementPeriod: criterion ? `${formatHomeNumber(criterion.measurementDays)} روز` : null,
      plan: null,
      planCoverage: value.planCoverage, visibleTaskCount: value.visibleTaskCount,
      tasks: decision.tasks.map(task => ({ id: task.id, action: task.action, assignee: task.assigneeId, scope: task.scopeId,
        deadline: task.dueAt })),
    },
    evidence: {
      kpis: criterion ? [...new Set([criterion.target.kpiId, criterion.guardrail.kpiId])] : [], signals: [],
      supporting: source?.evidenceRefs?.join('، ') || null, reference: source?.reference ?? null,
      reportId: source?.reportId, reportVersionRef: source?.reportVersionRef, documentRef: source?.documentRef,
      fragments: source?.documentFragments?.map(fragment => `${fragment.ordinal} · ${fragment.sha256}`),
      availability: value.source.availability,
    },
    historyCoverage: value.historyCoverage,
    history: (withheld || value.historyCoverage === 'withheld' ? [] : value.history).map(entry => ({
      id: String(entry.revision), date: entry.recordedAt, actor: entry.actorId, version: entry.cardVersion,
      status: statusOf(entry.status), event: entry.reviewAction ? reviewLabels[entry.reviewAction] ?? entry.reviewAction : null,
      detail: entry.feedback ?? undefined,
    })),
  }
}
