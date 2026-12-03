import assert from 'node:assert/strict'
import { mockSeniorDashboard } from '../../src/features/dashboard/fixtures/mock-senior-dashboard.ts'
import { seniorDashboardMockPath } from '../../src/features/dashboard/senior/senior-dashboard-api.ts'
import { dashboardAccessKey } from '../../src/shared/session/account-session.ts'

const testCookie = 'test-session=dashboard'

export function rootRequest(session, date, beforeArrival = false) {
  return { scopeId: session.dashboard.scopeId, authorizationKey: dashboardAccessKey(session), date, beforeArrival }
}

export function mockEndpoint(t, initialSession) {
  let cookie = testCookie
  let session = initialSession
  let handler
  mockSeniorDashboard('http://localhost:5080').configureServer({ middlewares: { use(path, middleware) {
    assert.equal(path, seniorDashboardMockPath)
    handler = middleware
  } } })

  function get(query = '') {
    let status
    const headers = new Headers()
    return new Promise((resolve) => {
      void handler({ method: 'GET', url: '/' + query, headers: { cookie } }, {
        setHeader(name, value) { headers.set(name, value) },
        writeHead(code, values) {
          status = code
          for (const [name, value] of Object.entries(values ?? {})) headers.set(name, value)
          return this
        },
        end(body) { resolve(new Response(body, { status, headers })) },
      })
    })
  }

  const fetch = t.mock.method(globalThis, 'fetch', async (input, options) => {
    if (input instanceof URL) {
      assert.equal(input.href, 'http://localhost:5080/api/account/session')
      return options.headers.Cookie === testCookie && session
        ? Response.json(session) : new Response(null, { status: 401 })
    }
    const url = new URL(input, 'http://localhost:4173')
    assert.equal(url.pathname, seniorDashboardMockPath)
    assert.equal(options.cache, 'no-store')
    assert.equal(options.credentials, 'same-origin')
    return get(url.search)
  })
  return { fetch, get, setSession(value) { session = value }, clearCookie() { cookie = '' } }
}
