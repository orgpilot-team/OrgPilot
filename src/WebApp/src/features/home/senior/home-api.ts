import type {
  DashboardDatesResponse, DecisionDetailsResponse, DecisionImpactResponse, DecisionWorklistResponse, EvidenceSnapshot,
  HomeHealthResponse, HomeSignalsResponse,
} from '../../../shared/api/account-contract.ts'
import { ProductHttpError, productRequest, productUrl } from '../../../shared/api/product-http.ts'
import type { AccountSession } from '../../../shared/session/account-session.ts'

export type HomeDashboard = NonNullable<AccountSession['dashboard']>
export type HomeReferenceDate = DashboardDatesResponse['dates'][number]

function checkSnapshot(snapshot: EvidenceSnapshot, dashboard: HomeDashboard, exact = true) {
  if ((exact && snapshot.id !== dashboard.snapshotId) || snapshot.policyVersion !== dashboard.policyVersion ||
    snapshot.organizationVersion !== dashboard.organizationVersion) throw new ProductHttpError(409)
}

function monitoringFence(dashboard: HomeDashboard, date?: HomeReferenceDate) {
  const expectedSnapshotId = dashboard.snapshotId
  if (!date || date.snapshot.id === expectedSnapshotId) return { expectedSnapshotId }
  return { expectedSnapshotId, dataThrough: date.dataThrough, expectedHistoricalSnapshotId: date.snapshot.id }
}

function checkMonitoringResponse(value: Pick<HomeHealthResponse, 'snapshot' | 'scopeId' | 'cutoff'>, dashboard: HomeDashboard,
  date?: HomeReferenceDate) {
  const expected = date?.snapshot
  checkSnapshot(value.snapshot, expected ? {
    ...dashboard, snapshotId: expected.id, organizationVersion: expected.organizationVersion, policyVersion: expected.policyVersion,
  } : dashboard)
  if (date && value.cutoff !== date.dataThrough) throw new ProductHttpError(409)
  if (value.scopeId !== dashboard.scopeId) throw new ProductHttpError(403)
}

export type ReviewMetric = {
  id: string; label: string; unit: string; direction: number; target: string; warn: string; crit: string
  latest: string | null; misses: number; weekDays: number; grade: string | null
  points: { date: string; value: string; met: boolean }[]
}
export type HealthReview = {
  from: string; through: string; score: number | null; healthy: number; warning: number; critical: number
  catalog: number; partial: number; metrics: ReviewMetric[] | null
}
export type HomeReview = Pick<HomeHealthResponse, 'snapshot' | 'scopeId' | 'cutoff'> & {
  recipientId: string; retained: HomeSignalsResponse | null
  nodes: { id: string; parentId: string | null; displayName: string | null; classification: string; alerts: { episodeId: string; title: string | null }[]; review: HealthReview }[]
}

export async function readHomeReview(dashboard: HomeDashboard, manager: string, signal: AbortSignal, date?: HomeReferenceDate) {
  const response = await fetch(productUrl('home/health-review', monitoringFence(dashboard, date)),
    { signal, cache: 'no-store', redirect: 'error' })
  if (!response.ok) throw new ProductHttpError(response.status)
  const data: HomeReview = await response.json()
  signal.throwIfAborted()
  checkMonitoringResponse(data, dashboard, date)
  if (data.recipientId !== manager || data.retained && data.retained.recipientId !== manager) throw new ProductHttpError(403)
  if (data.retained) checkMonitoringResponse(data.retained, dashboard, date)
  if (!data.cutoff || data.nodes.some(({ review: r }) => r.through > data.cutoff! ||
      r.score !== null && (!Number.isFinite(r.score) || r.score < 0 || r.score > 100) ||
      r.metrics?.some(m => m.points.some(day => day.date < r.from || day.date > data.cutoff!)))) throw new ProductHttpError(409)
  return data
}

export async function readHomeHealth(dashboard: HomeDashboard, signal: AbortSignal, date?: HomeReferenceDate) {
  const value = await productRequest<HomeHealthResponse>('GetHomeHealth',
    productUrl('home/health', monitoringFence(dashboard, date)), signal)
  checkMonitoringResponse(value, dashboard, date)
  return value
}

export async function readHomeSignals(dashboard: HomeDashboard, managerId: string, signal: AbortSignal,
  date?: HomeReferenceDate) {
  const value = await productRequest<HomeSignalsResponse>('GetHomeSignals',
    productUrl('home/signals', monitoringFence(dashboard, date)), signal)
  checkMonitoringResponse(value, dashboard, date)
  if (value.recipientId !== managerId) throw new ProductHttpError(403)
  return value
}

export async function readHomeDecisions(dashboard: HomeDashboard, signal: AbortSignal) {
  try {
    const { worklist, operationalDataAvailable } = await productRequest<DecisionWorklistResponse>('GetDecisionWorklist', productUrl('decisions', {
      includeHomeImpact: 'true', expectedSnapshotId: dashboard.snapshotId,
    }), signal)
    for (const { homeImpact } of worklist.decisions) {
      if (homeImpact?.snapshot) checkSnapshot(homeImpact.snapshot, dashboard)
      if (homeImpact?.latest) checkSnapshot(homeImpact.latest.snapshot, dashboard, false)
    }
    return { decisions: worklist.decisions, operationalDataAvailable }
  } catch (impactError) {
    signal.throwIfAborted()
    if (impactError instanceof ProductHttpError && [401, 403].includes(impactError.status)) throw impactError

    // Decision and task visibility is independent of the analytical Snapshot.
    const { worklist, operationalDataAvailable } = await productRequest<DecisionWorklistResponse>('GetDecisionWorklist',
      productUrl('decisions'), signal)
    return { decisions: worklist.decisions, operationalDataAvailable, impactError }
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
