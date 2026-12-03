import type { Connect, Plugin } from 'vite'
import { dashboardAccessKey, readAccountSession } from '../../../shared/session/account-session.ts'
import type { AnalyticalSnapshot } from '../analytics/dashboard-analytics-model'
import { isBusinessDate } from '../analytics/dashboard-api-validation.ts'
import { dashboardMockOrganizationScopeId, dashboardMockPath } from '../analytics/dashboard-mock-contract.ts'
import { effectiveScopeLinks, permitsScope, readScopedDashboardFixture, readScopedFixtureScope } from './scoped-dashboard-data.ts'
import { readSeniorDashboardFixture, selectReferenceSnapshot } from './senior-dashboard-data.ts'
import { readTeamWorkloadFixture } from './team-workload-data.ts'

function snapshotContext({ referenceDate, dataCutoff, revisionMorning, snapshotId }: AnalyticalSnapshot): AnalyticalSnapshot {
  return { referenceDate, dataCutoff, revisionMorning, snapshotId }
}

export function mockDashboardAnalytics(backendOrigin: string): Plugin {
  const accountSessionUrl = new URL('/api/account/session', backendOrigin)

  const readMockDashboard: Connect.SimpleHandleFunction = async (incoming, response) => {
    // Vite's Node request type has no inherited fields without the optional Node declarations.
    const request = incoming as Connect.IncomingMessage & {
      url?: string
      method?: string
      headers: { cookie?: string }
    }
    response.setHeader('Cache-Control', 'no-store')
    const url = new URL(request.url ?? '/', 'http://localhost')
    if (url.pathname !== '/') {
      response.writeHead(404).end()
      return
    }
    if (request.method !== 'GET') {
      response.writeHead(405, { Allow: 'GET' }).end()
      return
    }

    try {
      const sessionResponse = await fetch(accountSessionUrl, {
        headers: { Accept: 'application/json', Cookie: request.headers.cookie ?? '' },
        redirect: 'manual',
        signal: AbortSignal.timeout(5_000),
      })
      if (!sessionResponse.ok) {
        const status = sessionResponse.status
        response.writeHead(status === 401 || status === 403 ? status : 503).end()
        return
      }

      const session = readAccountSession(await sessionResponse.json())
      if (!session) {
        response.writeHead(503).end()
        return
      }
      const { dashboard } = session
      const authorizationKey = dashboardAccessKey(session)
      const team = dashboard?.managedScopeType === 'team' && dashboard.role === 'teamSupervisor'
      const scopedRoot = dashboard?.managedScopeType === 'unit' || team
      const organization = dashboard?.managedScopeType === 'organization' && dashboard.scopeId === dashboardMockOrganizationScopeId
      const visibleScopes = team
        ? dashboard.visibleScopes.filter(({ id }) => id === dashboard.scopeId)
        : organization
          ? dashboard.visibleScopes.filter(({ id, parentId }) => id === dashboard.scopeId || parentId === dashboard.scopeId)
          : dashboard?.visibleScopes
      const requestedScope = url.searchParams.get('scope')
      const scopeId = requestedScope ?? dashboard?.scopeId
      if (!authorizationKey || !dashboard || (!scopedRoot && !organization) || !scopeId || !visibleScopes ||
        !permitsScope(visibleScopes, dashboard.scopeId, scopeId)) {
        response.writeHead(403).end()
        return
      }

      const date = url.searchParams.get('date')
      const lateArrival = url.searchParams.get('lateArrival')
      const expectedSnapshot = url.searchParams.get('snapshot')
      if ((date !== null && !isBusinessDate(date)) || (lateArrival !== null && lateArrival !== 'before') ||
        ['scope', 'date', 'lateArrival', 'snapshot'].some((key) => url.searchParams.getAll(key).length > 1) ||
        (requestedScope !== null && (!date || !expectedSnapshot || scopeId === dashboard.scopeId)) ||
        (requestedScope === null && expectedSnapshot !== null)) {
        response.writeHead(400).end()
        return
      }

      const beforeArrival = lateArrival === 'before'
      const snapshots = selectReferenceSnapshot(date, beforeArrival)
      if (!snapshots) {
        response.writeHead(404).end()
        return
      }
      const snapshot = snapshotContext(snapshots.selected)
      const { referenceDate, snapshotId } = snapshot
      const rootScope = scopedRoot ? readScopedFixtureScope(dashboard.scopeId, referenceDate) : undefined
      if (scopedRoot && !rootScope) {
        response.writeHead(404).end()
        return
      }
      if (team && rootScope?.acceptsChildren !== false) {
        response.writeHead(403).end()
        return
      }
      const links = effectiveScopeLinks(visibleScopes, dashboard.scopeId, referenceDate)
      if (requestedScope !== null || rootScope) {
        if (!permitsScope(links, dashboard.scopeId, scopeId)) {
          response.writeHead(404).end()
          return
        }
        if (expectedSnapshot !== null && snapshotId !== expectedSnapshot) {
          response.writeHead(409).end()
          return
        }
        const beforeArrivalId = selectReferenceSnapshot(null, true)!.selected.snapshotId
        const data = readScopedDashboardFixture(scopeId, snapshot, links, beforeArrivalId)
        const root = requestedScope === null && rootScope ? {
          scope: rootScope,
          dates: snapshots.available.filter(({ referenceDate }) => readScopedFixtureScope(scopeId, referenceDate)).map(snapshotContext),
          correctionArrivalDate: data.correctedMetricIds.length > 0 ? snapshots.selected.correction?.arrivalDate ?? null : null,
        } : undefined
        const workload = team && root ? readTeamWorkloadFixture(session, snapshot) : undefined
        const body = { source: 'development-mock', authorizationKey, scopeId, beforeArrival, snapshot, data, ...root, workload }
        response.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(body))
        return
      }

      const visibleChildren = new Set(links.filter(({ parentId }) => parentId === scopeId).map(({ id }) => id))
      const fixture = readSeniorDashboardFixture(date, beforeArrival, visibleChildren)
      if (!fixture) {
        response.writeHead(404).end()
        return
      }
      const body = { source: 'development-mock', authorizationKey, scopeId, beforeArrival, ...fixture }
      response.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(body))
    } catch {
      response.writeHead(503).end()
    }
  }

  return {
    name: 'didrah-senior-dashboard-mock',
    configureServer(server) {
      server.middlewares.use(dashboardMockPath, readMockDashboard)
    },
  }
}
