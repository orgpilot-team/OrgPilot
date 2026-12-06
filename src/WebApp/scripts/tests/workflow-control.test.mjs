import assert from 'node:assert/strict'
import { mkdtemp, readFile, readdir, rm, rmdir, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { test } from 'node:test'
import { createLogger, createServer, isFileLoadingAllowed, resolveConfig } from 'vite'
import { dashboardMockPath } from '../../src/features/dashboard/analytics/dashboard-mock-contract.ts'
import { mockDashboardAnalytics } from '../../src/features/dashboard/fixtures/mock-dashboard-analytics.ts'
import { createWorkflowMockAdapter, workflowMockPath } from '../../src/features/workflow-control/workflow-control-api.ts'
import { workflowStageIds } from '../../src/features/workflow-control/workflow-control-model.ts'
import { readWorkflowResponse } from '../../src/features/workflow-control/workflow-control-validation.ts'
import { mockWorkflowControl } from '../../src/features/workflow-control/fixtures/mock-workflow-control.ts'

const signal = new AbortController().signal
const testCookie = 'test-session=workflow'
const backendOrigin = 'http://localhost:5080'
const configFile = fileURLToPath(new URL('../../vite.config.ts', import.meta.url))
const fixtureFile = fileURLToPath(new URL(
  '../../src/features/workflow-control/fixtures/workflow-reference-data.json', import.meta.url))
const visibleScopes = [
  ['ORG', null], ['U_OPS', 'ORG'], ['U_SAL', 'ORG'], ['U_SUP', 'ORG'],
].map(([id, parentId]) => ({ id, parentId }))

function account(overrides = {}) {
  return {
    managerId: 'test-manager', canManageAccounts: false, antiforgeryToken: 'test-token', pageAccess: 'authorized',
    capabilities: ['workflow-control'],
    dashboard: {
      role: 'seniorManager', managedScopeType: 'organization', scopeId: 'ORG',
      visibleScopes, organizationVersion: 'org-test', policyVersion: 'policy-test', snapshotId: 'account-test',
    },
    ...overrides,
  }
}

function endpoint(t, fixtureUrl) {
  let session = account()
  let cookie = testCookie
  let backendStatus
  let handler
  mockWorkflowControl(backendOrigin, fixtureUrl).configureServer({
    config: { logger: { error: assert.fail } },
    middlewares: { use(path, middleware) {
      assert.equal(path, workflowMockPath)
      handler = middleware
    } },
  })

  function request(url = '/', method = 'GET') {
    let status
    const headers = new Headers()
    return new Promise((resolve) => {
      void handler({ method, url, headers: { cookie } }, {
        setHeader(name, value) { headers.set(name, value) },
        writeHead(code, values = {}) {
          status = code
          for (const [name, value] of Object.entries(values)) headers.set(name, value)
          return this
        },
        end(body) { resolve(new Response(body, { status, headers })) },
      })
    })
  }

  t.mock.method(globalThis, 'fetch', async (input, options) => {
    if (input instanceof URL) {
      assert.equal(input.href, 'http://localhost:5080/api/account/session')
      assert.equal(options.redirect, 'manual')
      if (backendStatus) return new Response(null, { status: backendStatus })
      return options.headers.Cookie === testCookie
        ? Response.json(session) : new Response(null, { status: 401 })
    }
    const url = new URL(input, 'http://localhost:4173')
    assert.equal(url.pathname, workflowMockPath)
    assert.equal(options.cache, 'no-store')
    assert.equal(options.credentials, 'same-origin')
    return request('/' + url.search)
  })

  return {
    request,
    setBackendStatus(value) { backendStatus = value },
    setCookie(value) { cookie = value },
    setSession(value) { session = value },
  }
}

test('latest read includes every stage, its registered deadline and median target, and official workflow KPIs', async (t) => {
  endpoint(t)
  const result = await createWorkflowMockAdapter().read({}, signal)
  assert.equal(result.kind, 'available')
  const { selection, availableSnapshots } = result.read
  assert.deepEqual(selection.snapshot, availableSnapshots[0])
  assert.equal(availableSnapshots.length, 9)
  assert.equal(new Set(availableSnapshots.map(({ observationDate }) => observationDate)).size, 8)
  assert.equal(selection.snapshot.observationDate, '2026-10-20')
  assert.equal(selection.provenance.kind, 'dataset')
  const expected = [
    ['K_WF1_SLA', 78.1, 90, 82, 70, 'warning'],
    ['K_WF2_SLA', 100, 90, 80, 70, 'normal'],
    ['K_WF3_SLA_7D', 65.1, 65, 50, 40, 'normal'],
  ]
  const targets = [[0.25, 4, 3, 24, null], [4, 18, 8], [8, 48, 96, 400]]
  const deadlines = [[1, 12, 6, 'order-promise', 'none'], [8, 36, 24], [24, 72, 120, 720]]
  for (const [index, workflow] of selection.workflows.entries()) {
    const { id, stages, kpi, window, severity } = workflow
    assert.deepEqual(stages.map((stage) => stage.id), workflowStageIds[id])
    assert.deepEqual(stages.map(({ deadline }) => deadline.hours ?? deadline.kind), deadlines[index])
    assert.deepEqual(stages.map(({ medianTargetHours }) => medianTargetHours), targets[index])
    assert.deepEqual([kpi.id, kpi.value.value, kpi.target, kpi.warning, kpi.critical, severity], expected[index])
    assert.equal(window.startDate, id === 'WF3' ? '2026-10-14' : '2026-10-20')
    assert.equal(window.endDate, '2026-10-20')
    assert.ok(stages.every(({ completionDate, backlogAsOfDate }) =>
      completionDate === window.endDate && backlogAsOfDate === window.endDate))
  }
  const [wf1, wf2, wf3] = selection.workflows
  const followUp = wf1.stages[4]
  assert.equal(followUp.participation, 'optional')
  assert.equal(followUp.medianTargetHours, null)
  assert.equal(followUp.completed.availability, 'available')
  for (const metric of [followUp.open, followUp.overdue, ...Object.values(followUp.sla)]) {
    assert.deepEqual(metric, { availability: 'not-applicable', freshness: 'unknown', value: null })
  }
  assert.equal(wf1.stages[3].deadline.kind, 'order-promise')
  assert.equal(wf2.stages[1].participation, 'bypassable')
  assert.equal(wf2.stages[1].open.availability, 'partial')
  assert.equal(wf3.stages[0].ownership.kind, 'unresolved')
  assert.equal(wf3.stages[1].abandoned.value, 1_612)
  assert.ok(wf3.stages[1].open.value < wf3.stages[1].abandoned.value)
})

test('dates keep both immutable revisions and filter events after the observation date', async (t) => {
  endpoint(t)
  const adapter = createWorkflowMockAdapter()
  const observationDate = '2026-09-26'
  const revised = (await adapter.read({ observationDate }, signal)).read
  const original = revised.availableSnapshots.find((entry) =>
    entry.observationDate === observationDate && entry.dataCutoff === observationDate)
  const before = (await adapter.read({ observationDate, snapshotId: original.id }, signal)).read.selection
  const after = revised.selection
  assert.notEqual(before.snapshot.id, after.snapshot.id)
  assert.notEqual(before.provenance.inputsSha256, after.provenance.inputsSha256)
  assert.equal(after.snapshot.dataCutoff, '2026-09-27')
  assert.equal(after.snapshot.revisionMorning, '2026-09-28')
  assert.equal(before.workflows[1].kpi.value.availability, 'missing')
  assert.equal(before.workflows[1].severity, 'unknown')
  assert.equal(before.workflows[0].stages[4].completed.value, null)
  assert.equal(after.workflows[1].kpi.value.value, 94.7)
  assert.deepEqual(before.workflows[2], after.workflows[2])
  assert.equal(after.workflows[1].window.endDate, observationDate)
  const nextDay = (await adapter.read({ observationDate: '2026-09-27' }, signal)).read.selection
  assert.equal(nextDay.provenance.inputsSha256, after.provenance.inputsSha256)
  assert.notEqual(nextDay.workflows[1].kpi.value.value, after.workflows[1].kpi.value.value)
  assert.equal((await adapter.read({ observationDate: '2026-09-27', snapshotId: original.id }, signal)).kind, 'missing')
  assert.equal((await adapter.read({ snapshotId: original.id }, signal)).read.selection.snapshot.id, original.id)
})

test('synthetic states require explicit selection and keep all assessment dimensions independent', async (t) => {
  endpoint(t)
  const { read } = await createWorkflowMockAdapter('display-states').read({}, signal)
  assert.deepEqual(read.availableSnapshots, [read.selection.snapshot])
  assert.equal(read.selection.provenance.kind, 'synthetic')
  const [wf1, wf2, wf3] = read.selection.workflows
  const picking = wf1.stages[1]
  assert.equal(picking.severity, 'critical')
  assert.deepEqual(picking.relatedMetrics.map((metric) => metric.severity), ['critical', 'warning'])
  assert.equal(picking.signals.value[0].lifecycle, 'ongoing')
  assert.equal(wf1.stages[2].severity, 'normal')
  assert.equal(wf2.stages[1].applicability, 'not-applicable')
  assert.equal(wf2.stages[1].severity, 'unknown')
  const firstContact = wf3.stages[0]
  assert.equal(wf3.severity, 'normal')
  assert.equal(firstContact.severity, 'warning')
  assert.equal(firstContact.completed.value, 0)
  assert.equal(firstContact.completed.freshness, 'stale')
  assert.deepEqual(firstContact.sla.percentage, {
    availability: 'empty-eligible-population', value: null, freshness: 'stale',
  })
  const noScenario = await createWorkflowMockAdapter().read({ snapshotId: read.selection.snapshot.id }, signal)
  assert.equal(noScenario.kind, 'missing')
})

test('workflow mock authorizes the observed organization session and denies missing credentials, permissions or scope', async (t) => {
  const server = endpoint(t)
  const adapter = createWorkflowMockAdapter()
  const response = await server.request()
  assert.equal(response.status, 200)
  assert.equal(response.headers.get('cache-control'), 'no-store')
  server.setCookie('')
  assert.equal((await adapter.read({}, signal)).kind, 'unauthenticated')
  const unauthenticated = await server.request('/?scenario=display-states')
  assert.equal(unauthenticated.status, 401)
  assert.equal(await unauthenticated.text(), '')
  server.setCookie(testCookie)
  const dashboard = account().dashboard
  for (const session of [account({ capabilities: ['dashboard'] }),
    account({ dashboard: { ...dashboard, role: 'unitManager' } }),
    account({ dashboard: { ...dashboard, role: 'unitManager', managedScopeType: 'unit', scopeId: 'U_OPS' } }),
    account({ dashboard: { ...dashboard, role: 'teamSupervisor', managedScopeType: 'team', scopeId: 'T_WH' } }),
    account({ dashboard: { ...dashboard, scopeId: 'OTHER' } }),
    account({ managerId: null, dashboard: null, pageAccess: 'forbidden', capabilities: [] })]) {
    server.setSession(session)
    assert.equal((await adapter.read({}, signal)).kind, 'unauthorized')
    const denied = await server.request('/?scenario=display-states')
    assert.equal(denied.status, 403)
    assert.equal(await denied.text(), '')
  }
  server.setSession(account({ dashboard: null, pageAccess: 'unavailable', capabilities: [] }))
  assert.equal((await adapter.read({}, signal)).kind, 'unavailable')
  server.setSession({ invalid: true })
  assert.equal((await adapter.read({}, signal)).kind, 'unavailable')
  server.setBackendStatus(503)
  assert.equal((await adapter.read({}, signal)).kind, 'unavailable')
  server.setBackendStatus(403)
  assert.equal((await adapter.read({}, signal)).kind, 'unauthorized')
})

test('workflow mock rejects a projection from another organization and excludes its snapshot from the history', async (t) => {
  const folder = await mkdtemp(join(tmpdir(), 'didrah-workflow-scope-test-'))
  const file = join(folder, 'workflow-reference-data.json')
  t.after(async () => {
    await rm(file, { force: true })
    await rmdir(folder)
  })
  const fixture = JSON.parse(await readFile(fixtureFile, 'utf8'))
  const unrelated = fixture.snapshots.at(-1)
  const authorized = fixture.snapshots.at(-2)
  unrelated.organizationScopeId = 'OTHER'
  await writeFile(file, JSON.stringify(fixture))

  const server = endpoint(t, pathToFileURL(file))
  assert.equal((await server.request()).status, 403)
  const response = await server.request(`/?snapshot=${authorized.snapshot.id}`)
  assert.equal(response.status, 200)
  const body = await response.json()
  assert.equal(body.selection.organizationScopeId, 'ORG')
  assert.ok(!body.availableSnapshots.some(({ id }) => id === unrelated.snapshot.id))
})

test('mock boundary rejects extra scope, invalid date, duplicate filters and other methods', async (t) => {
  const server = endpoint(t)
  for (const url of ['/?scope=ORG', '/?date=2026-02-29', '/?date=2026-09-26&date=2026-09-27',
    '/?scenario=unknown', '/?snapshot=']) {
    assert.equal((await server.request(url)).status, 400, url)
  }
  assert.equal((await server.request('/', 'POST')).status, 405)
  assert.equal((await server.request('/subpath')).status, 404)
})

test('adapter validation rejects mixed snapshots, misplaced stages, and impossible SLA values', async (t) => {
  const server = endpoint(t)
  const body = await (await server.request()).json()
  assert.ok(readWorkflowResponse(body))
  const invalid = [
    (copy) => { copy.availableSnapshots[0].dataCutoff = '2026-10-19' },
    (copy) => { copy.selection.workflows[0].stages[0].completionDate = '2026-10-19' },
    (copy) => { copy.selection.workflows[0].stages[0].id = 'WF3.1' },
    (copy) => { copy.selection.workflows[0].sla.withinSla.value = Number.MAX_SAFE_INTEGER },
    (copy) => { copy.selection.workflows[0].kpi.value.value = 101 },
  ]
  for (const corrupt of invalid) {
    const copy = structuredClone(body)
    corrupt(copy)
    assert.equal(readWorkflowResponse(copy), null)
  }
})

test('validation accepts each snapshot and rejects inconsistent counts and SLA percentages', async (t) => {
  const server = endpoint(t)
  const latest = await (await server.request()).json()
  const synthetic = await (await server.request('/?scenario=display-states')).json()
  for (const { id } of latest.availableSnapshots) {
    assert.ok(readWorkflowResponse(await (await server.request(`/?snapshot=${id}`)).json()), id)
  }
  assert.ok(readWorkflowResponse(synthetic))

  const invalid = {
    'overdue exceeds open': (workflow, stage) => { stage.overdue.value = stage.open.value + 1 },
    'within SLA exceeds eligible': (workflow) => { workflow.sla.withinSla.value = workflow.sla.eligible.value + 1 },
    'workflow result exceeds SQL precision': (workflow) => { workflow.sla.percentage.value += 0.01 },
    'workflow percentage has a different numerator': (workflow) => { workflow.sla.percentage.value = 1 },
    'stage percentage has a different numerator': (workflow, stage) => { stage.sla.percentage.value = 1 },
    'empty eligible population has a percentage': (workflow, stage) => {
      stage.sla.eligible.value = 0
      stage.sla.withinSla.value = 0
      stage.sla.percentage.value = 0
    },
  }
  for (const [name, corrupt] of Object.entries(invalid)) {
    const copy = structuredClone(latest)
    const workflow = copy.selection.workflows[0]
    corrupt(workflow, workflow.stages[0])
    assert.equal(readWorkflowResponse(copy), null, name)
  }

  const copy = structuredClone(latest)
  const [workflow] = copy.selection.workflows
  const [stage] = workflow.stages
  const measure = (value, availability = 'available') => ({ availability, value, freshness: 'current' })
  workflow.sla = { withinSla: measure(1), eligible: measure(16), percentage: measure(6.3) }
  stage.open = measure(0)
  stage.overdue = measure(0, 'partial')
  stage.sla = { withinSla: measure(1, 'partial'), eligible: measure(3, 'partial'), percentage: measure(100 / 3, 'partial') }
  assert.ok(readWorkflowResponse(copy), 'SQL rounds a tie up and the partial stage keeps its full ratio')
  stage.sla.withinSla = measure(0)
  stage.sla.percentage = measure(0)
  assert.ok(readWorkflowResponse(copy), 'zero percent with a positive eligible population')
  stage.sla.percentage = measure(null, 'partial')
  assert.ok(readWorkflowResponse(copy), 'a partial percentage may be null even when counts are present')
  stage.open = measure(null, 'missing')
  stage.overdue = measure(2, 'partial')
  assert.ok(readWorkflowResponse(copy), 'an unavailable count does not imply zero')
})

function enableMock(t) {
  const flag = 'VITE_DIDRAH_MOCK_ANALYTICS'
  const previous = process.env[flag]
  process.env[flag] = 'true'
  t.after(() => {
    if (previous === undefined) delete process.env[flag]
    else process.env[flag] = previous
  })
  return flag
}

async function startVite(t, config) {
  const vite = await createServer({
    ...config,
    mode: 'development',
    appType: 'custom',
    optimizeDeps: { noDiscovery: true, include: [] },
    server: { host: '127.0.0.1', ws: false, watch: null },
  })
  t.after(() => vite.close())
  await vite.listen(0)
  return `http://127.0.0.1:${vite.httpServer.address().port}`
}

function mockAccountFetch(t) {
  const realFetch = globalThis.fetch
  t.mock.method(globalThis, 'fetch', async (input, options) => {
    if (String(input) !== `${backendOrigin}/api/account/session`) return realFetch(input, options)
    switch (options.headers.Cookie) {
      case testCookie: return Response.json(account({ capabilities: ['dashboard', 'workflow-control'] }))
      case 'test-session=dashboard': return Response.json(account({ capabilities: ['dashboard'] }))
      default: return new Response(null, { status: 401 })
    }
  })
}

test('Vite enables the mock only in opted-in development serve and denies direct fixture reads', async (t) => {
  const flag = enableMock(t)
  const resolve = (command, mode, preview = false) => resolveConfig({ configFile, mode }, command, mode, mode, preview)
  const enabled = (config) => config.plugins.some(({ name }) => name === 'didrah-workflow-control-mock')
  process.env[flag] = 'false'
  assert.equal(enabled(await resolve('serve', 'development')), false)
  process.env[flag] = 'true'
  const config = await resolve('serve', 'development')
  assert.equal(enabled(config), true)
  assert.equal(isFileLoadingAllowed(config, fixtureFile), false)
  assert.equal(enabled(await resolve('serve', 'development', true)), false)
  assert.equal(enabled(await resolve('build', 'production')), false)
})

test('the local Vite HTTP server denies raw fixture and module requests', async (t) => {
  enableMock(t)
  mockAccountFetch(t)
  const origin = await startVite(t, { configFile, logLevel: 'silent' })
  const workflow = await fetch(origin + workflowMockPath, { headers: { Cookie: testCookie } })
  assert.equal(workflow.status, 200)
  assert.ok(readWorkflowResponse(await workflow.json()))
  const path = '/src/features/workflow-control/fixtures/workflow-reference-data.json'
  for (const request of [path, `${path}?raw`, `${path}?import`, `/@fs/${fixtureFile.replaceAll('\\', '/')}`,
    '/src/features/workflow-control/fixtures/mock-workflow-control.ts?import']) {
    const response = await fetch(origin + request)
    assert.equal(response.status, 403, request)
    assert.doesNotMatch(await response.text(), /arka-workflow-|synthetic-display-states/)
  }
})

test('Vite applies separate authorization to workflow and Dashboard reads', async (t) => {
  enableMock(t)
  mockAccountFetch(t)
  const origin = await startVite(t, { configFile, logLevel: 'silent' })
  const get = (path, cookie) => fetch(origin + path, { headers: { Cookie: cookie } })

  assert.equal((await get(workflowMockPath, testCookie)).status, 200)
  assert.equal((await get(workflowMockPath, 'test-session=dashboard')).status, 403)
  assert.equal((await get(dashboardMockPath, 'test-session=dashboard')).status, 200)
  assert.equal((await get(dashboardMockPath, '')).status, 401)
  assert.equal((await get(`${dashboardMockPath}?scope=T_WH`, testCookie)).status, 403)
})

test('missing, malformed and invalid Workflow fixtures do not disable the Dashboard mock', async (t) => {
  const folder = await mkdtemp(join(tmpdir(), 'didrah-workflow-test-'))
  const file = join(folder, 'workflow-reference-data.json')
  t.after(async () => {
    await rm(file, { force: true })
    await rmdir(folder)
  })
  const invalid = JSON.parse(await readFile(fixtureFile, 'utf8'))
  invalid.snapshots[0].workflows[0].sla.percentage.value = 1
  const marker = 'fixture-content-must-stay-private'
  invalid.scenarios['display-states'].provenance.scenario = marker
  mockAccountFetch(t)

  for (const [content, diagnostic] of [[null, 'Cannot read'], [`{"${marker}":`, 'invalid JSON'],
    [JSON.stringify(invalid), 'does not match the view model']]) {
    await t.test(diagnostic, async (subtest) => {
      if (content !== null) await writeFile(file, content)
      const logger = createLogger('silent')
      const errors = subtest.mock.method(logger, 'error', () => {})
      const origin = await startVite(subtest, {
        configFile: false, customLogger: logger,
        plugins: [mockDashboardAnalytics(backendOrigin), mockWorkflowControl(backendOrigin, pathToFileURL(file))],
      })
      const workflowUrl = origin + workflowMockPath
      assert.equal((await fetch(workflowUrl)).status, 401)
      assert.equal((await fetch(workflowUrl, { headers: { Cookie: 'test-session=dashboard' } })).status, 403)
      assert.equal(errors.mock.callCount(), 0, 'denied requests do not read the fixture')

      const options = { headers: { Cookie: testCookie } }
      for (const url of [workflowUrl, `${workflowUrl}?scenario=display-states`]) {
        const unavailable = await fetch(url, options)
        assert.equal(unavailable.status, 503)
        assert.equal(unavailable.headers.get('cache-control'), 'no-store')
        assert.equal(await unavailable.text(), '')
      }
      assert.equal(errors.mock.callCount(), 1)
      const [message] = errors.mock.calls[0].arguments
      assert.ok(message.includes(diagnostic), message)
      assert.ok(!message.includes(marker), message)

      const dashboard = await fetch(origin + dashboardMockPath, options)
      assert.equal(dashboard.status, 200)
      assert.equal((await dashboard.json()).source, 'development-mock')
    })
  }
})

test('production build excludes workflow mock data and routes', async () => {
  const dist = new URL('../../dist/', import.meta.url)
  const files = (await readdir(dist, { recursive: true })).filter((file) => /\.(?:html|js|json|map)$/.test(file))
  assert.ok(files.some((file) => file.endsWith('.js')), 'Run the production build first.')
  const contents = await Promise.all(files.map((file) => readFile(new URL(file.replaceAll('\\', '/'), dist), 'utf8')))
  for (const marker of [workflowMockPath, 'arka-workflow-', 'synthetic-display-states', 'issue-46-provisional-v1',
    'workflow-reference-data']) {
    assert.ok(contents.every((source) => !source.includes(marker)), marker)
  }
})
