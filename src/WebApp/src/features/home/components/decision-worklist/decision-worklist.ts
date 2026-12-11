import { productRequest, productUrl } from '../../../../shared/api/product-http'

export type MetricCriterion = {
  kpiId: string
  entityId: string
  value: number
  comparison: number
}

export type Decision = {
  id: string
  action: string | null
  status: string
  cardVersion: number | null
  cardHash: string | null
  affectedScopes: string[] | null
  criterion: { target: MetricCriterion; guardrail: MetricCriterion; measurementDays: number } | null
  deadline: string | null
  approverId: string | null
  feedback: string | null
  canReview: boolean
  canRevise: boolean
  measurementStartsAt: string | null
  effect: { evaluatedThrough: string; status: string } | null
  tasks: Task[]
}

export type Task = {
  id: string
  action: string
  scopeId: string
  assigneeId: string
  dueAt: string
  prerequisiteId: string | null
  waitingForPrerequisite: boolean
  overdue: boolean
  status: string
  canUpdate: boolean
  history: {
    actorId: string
    recordedAt: string
    update: { status: number; executedAt: string | null; evidenceReference: string | null }
  }[]
}

export type ReportProposal = {
  sourceRef: string
  action: string
  requiredScopes: string[]
  deadline: string
  criterion: NonNullable<Decision['criterion']>
}

export type Worklist = {
  antiforgeryToken: string
  worklist: {
    decisions: Decision[]
    visibleScopes: string[]
    assignableManagers: { id: string; scopeId: string }[]
    canPropose: boolean
    proposals: ReportProposal[]
  }
}

export async function readWorklist(signal: AbortSignal): Promise<Worklist> {
  const value = await productRequest<Worklist>('GetDecisionWorklist', productUrl('decisions'), signal)
  if (!value.antiforgeryToken) throw new Error('Missing worklist token')
  return value
}

export async function writeDecision(token: string, relativePath: string, data: unknown, signal: AbortSignal) {
  const operation = relativePath === '' ? 'ProposeDecision' : relativePath === '/from-report' ? 'AdoptReportDecision'
    : relativePath === '/signals/close' ? 'CloseSignal' : relativePath === '/signals/refer' ? 'ReferSignal'
      : /^\/[^/]+\/review$/.test(relativePath) ? 'ReviewDecision'
        : /^\/[^/]+\/tasks\/[^/]+$/.test(relativePath) ? 'UpdateDecisionTask' : null
  if (!operation) throw new Error('Unknown worklist operation')
  await productRequest<void>(operation, '/api/account/decisions' + relativePath, signal, { body: data, token })
}
