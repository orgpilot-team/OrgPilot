import type { Connect, Plugin } from 'vite'
import { readAccountSession } from '../../../shared/session/account-session.ts'
import { seniorDashboardMockPath } from '../senior/senior-dashboard-api.ts'
import type { SeniorDashboardMockResponse } from '../senior/senior-dashboard-api.ts'
import { fixtureScopeId, seniorDashboardFixture } from './senior-dashboard-data.ts'

export function mockSeniorDashboard(backendOrigin: string): Plugin {
  const accountSessionUrl = new URL('/api/account/session', backendOrigin)

  const readMockDashboard: Connect.SimpleHandleFunction = async (incoming, response) => {
    // Vite's Node request type has no inherited fields without the optional Node declarations.
    const request = incoming as Connect.IncomingMessage & {
      url?: string
      method?: string
      headers: { cookie?: string }
    }
    response.setHeader('Cache-Control', 'no-store')
    if (request.url !== '/') {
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
      const dashboard = session.dashboard
      if (!dashboard || dashboard.managedScopeType !== 'organization' || dashboard.scopeId !== fixtureScopeId ||
        !session.capabilities.includes('dashboard') || !dashboard.visibleScopes.some(({ id }) => id === fixtureScopeId)) {
        response.writeHead(403).end()
        return
      }

      const visibleChildren = new Set(dashboard.visibleScopes.filter(({ parentId }) => parentId === fixtureScopeId).map(({ id }) => id))
      const body: SeniorDashboardMockResponse = {
        source: 'development-mock',
        data: { ...seniorDashboardFixture, units: seniorDashboardFixture.units.filter(({ id }) => visibleChildren.has(id)) },
      }
      response.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(body))
    } catch {
      response.writeHead(503).end()
    }
  }

  return {
    name: 'didrah-senior-dashboard-mock',
    configureServer(server) {
      server.middlewares.use(seniorDashboardMockPath, readMockDashboard)
    },
  }
}
