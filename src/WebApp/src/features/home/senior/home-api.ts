import type {
  DecisionDetailsResponse, DecisionImpactResponse, DecisionWorklistResponse, EvidenceSnapshot,
  HomeHealthResponse, HomeSignalsResponse,
} from '../../../shared/api/account-contract.ts'
import { ProductHttpError, productRequest, productUrl } from '../../../shared/api/product-http.ts'
import type { AccountSession } from '../../../shared/session/account-session.ts'

export type HomeDashboard = NonNullable<AccountSession['dashboard']>

function checkSnapshot(snapshot: EvidenceSnapshot, dashboard: HomeDashboard, exact = true) {
  if ((exact && snapshot.id !== dashboard.snapshotId) || snapshot.policyVersion !== dashboard.policyVersion ||
    snapshot.organizationVersion !== dashboard.organizationVersion) throw new ProductHttpError(409)
}

export async function readHomeHealth(dashboard: HomeDashboard, signal: AbortSignal) {
  const value = await productRequest<HomeHealthResponse>('GetHomeHealth', productUrl('home/health', {
    expectedSnapshotId: dashboard.snapshotId,
  }), signal)
  checkSnapshot(value.snapshot, dashboard)
  if (value.scopeId !== dashboard.scopeId) throw new ProductHttpError(403)
  return value
}

export async function readHomeSignals(dashboard: HomeDashboard, managerId: string, signal: AbortSignal) {
  const value = await productRequest<HomeSignalsResponse>('GetHomeSignals', productUrl('home/signals', {
    expectedSnapshotId: dashboard.snapshotId,
  }), signal)
  checkSnapshot(value.snapshot, dashboard)
  if (value.scopeId !== dashboard.scopeId || value.recipientId !== managerId) throw new ProductHttpError(403)
  return value
}

export async function readHomeDecisions(dashboard: HomeDashboard, signal: AbortSignal) {
  try {
    const { worklist } = await productRequest<DecisionWorklistResponse>('GetDecisionWorklist', productUrl('decisions', {
      includeHomeImpact: 'true', expectedSnapshotId: dashboard.snapshotId,
    }), signal)
    for (const { homeImpact } of worklist.decisions) {
      if (homeImpact?.snapshot) checkSnapshot(homeImpact.snapshot, dashboard)
      if (homeImpact?.latest) checkSnapshot(homeImpact.latest.snapshot, dashboard, false)
    }
    return { decisions: worklist.decisions }
  } catch (impactError) {
    signal.throwIfAborted()
    if (impactError instanceof ProductHttpError && [401, 403].includes(impactError.status)) throw impactError

    // Decision and task visibility is independent of the analytical Snapshot.
    const { worklist } = await productRequest<DecisionWorklistResponse>('GetDecisionWorklist', productUrl('decisions'), signal)
    return { decisions: worklist.decisions, impactError }
  }
}

export async function readDecisionDetails(id: string, signal: AbortSignal) {
  const value = await productRequest<DecisionDetailsResponse>('GetDecisionDetails',
    productUrl(`decisions/${encodeURIComponent(id)}`), signal)
  if (value.decision.id !== id) throw new ProductHttpError(404)
  return value
}

export async function readImpactDetails(dashboard: HomeDashboard, id: string, assessmentId: string | undefined,
  signal: AbortSignal) {
  const value = await productRequest<DecisionImpactResponse>('GetDecisionImpact',
    productUrl(`decisions/${encodeURIComponent(id)}/impact`, { expectedSnapshotId: dashboard.snapshotId, assessmentId }), signal)
  if (value.decisionId !== id) throw new ProductHttpError(404)
  if (value.snapshot) checkSnapshot(value.snapshot, dashboard)
  for (const item of value.history) checkSnapshot(item.snapshot, dashboard, false)
  if (value.latest) checkSnapshot(value.latest.snapshot, dashboard, false)
  if (value.selected) {
    const { assessment, chart } = value.selected
    checkSnapshot(assessment.snapshot, dashboard, false)
    checkSnapshot(chart.snapshot, dashboard, false)
    const expected = value.history.find(item => item.id === (assessmentId ?? value.latest?.id))
    if (assessment.id !== expected?.id || assessment.snapshot.id !== expected.snapshot.id ||
      assessment.snapshot.id !== chart.snapshot.id) throw new ProductHttpError(409)
  }
  return value
}
