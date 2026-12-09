import assert from 'node:assert/strict'
import { mkdtemp, readFile, readdir, rm, rmdir, writeFile } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { test } from 'node:test'
import { createLogger, createServer, isFileLoadingAllowed, resolveConfig } from 'vite'
import { dashboardMockPath } from '../../src/features/dashboard/analytics/dashboard-mock-contract.ts'
import { mockDashboardAnalytics } from '../../src/features/dashboard/fixtures/mock-dashboard-analytics.ts'
import {
  createWorkflowMockAdapter, workflowMockPath, workflowMockRecordsSuffix,
} from '../../src/features/workflow-control/workflow-control-api.ts'
import { workflowStageIds } from '../../src/features/workflow-control/workflow-control-model.ts'
import { readWorkflowResponse } from '../../src/features/workflow-control/workflow-control-validation.ts'
import { mockWorkflowControl } from '../../src/features/workflow-control/fixtures/mock-workflow-control.ts'
import { readSupportingFixture } from '../../src/features/workflow-control/fixtures/mock-workflow-records.ts'
import supportingFixture from '../../src/features/workflow-control/fixtures/workflow-supporting-records.json' with { type: 'json' }

const signal = new AbortController().signal
const testCookie = 'test-session=workflow'
const backendOrigin = 'http://localhost:5080'
const configFile = fileURLToPath(new URL('../../vite.config.ts', import.meta.url))
const fixtureFile = fileURLToPath(new URL(
  '../../src/features/workflow-control/fixtures/workflow-reference-data.json', import.meta.url))
const supportingFixtureFile = fileURLToPath(new URL(
  '../../src/features/workflow-control/fixtures/workflow-supporting-records.json', import.meta.url))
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

function endpoint(t, fixtureUrl, recordOptions, logError = assert.fail) {
  let session = account()
  let cookie = testCookie
  let backendStatus
  let handler
  mockWorkflowControl(backendOrigin, fixtureUrl, recordOptions).configureServer({
    config: { logger: { error: logError } },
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
    assert.ok([workflowMockPath, workflowMockPath + workflowMockRecordsSuffix].includes(url.pathname))
    assert.equal(options.cache, 'no-store')
    assert.equal(options.credentials, 'same-origin')
    return request((url.pathname.slice(workflowMockPath.length) || '/') + url.search)
  })

  return {
    request,
    setBackendStatus(value) { backendStatus = value },
    setCookie(value) { cookie = value },
    setSession(value) { session = value },
  }
}

const [payment, picking, complaints, leads] = supportingFixture.populations
const recordOptions = { recordManagerIds: ['test-manager'] }

test('an active Workflow mock recovers after a contract-incompatible fixture is regenerated', async (t) => {
  const folder = await mkdtemp(join(tmpdir(), 'didrah-workflow-regeneration-'))
  const file = join(folder, 'workflow-reference-data.json')
  const recordFile = join(folder, 'workflow-supporting-records.json')
  t.after(async () => {
    await rm(file, { force: true })
    await rm(recordFile, { force: true })
    await rmdir(folder)
  })
  const regenerated = await readFile(fixtureFile, 'utf8')
  const oldContract = JSON.parse(regenerated)
  delete oldContract.scenarios['display-states'].workflows[0].stages[0].health.evidenceRefs
  await writeFile(file, JSON.stringify(oldContract))
  const regeneratedRecords = await readFile(supportingFixtureFile, 'utf8')
  const oldRecords = JSON.parse(regeneratedRecords)
  oldRecords.populations[0].selection.snapshotId = 'outdated-snapshot'
  await writeFile(recordFile, JSON.stringify(oldRecords))

  const diagnostics = []
  const { request } = endpoint(t, pathToFileURL(file),
    { ...recordOptions, recordFixtureUrl: pathToFileURL(recordFile) }, (message) => diagnostics.push(message))
  const adapter = createWorkflowMockAdapter()
  assert.deepEqual(await adapter.read({}, signal), { kind: 'unavailable' })
  assert.equal((await request()).status, 503)
  assert.deepEqual(diagnostics, ['[Workflow mock] workflow-reference-data.json does not match the consumption contract.'])

  await writeFile(file, regenerated)
  const recovered = await adapter.read({}, signal)
  assert.equal(recovered.kind, 'available')
  assert.equal(recovered.read.selection.snapshot.id, oldContract.snapshots.at(-1).snapshot.id)
  const qualification = recovered.read.selection.workflows[2].stages[1]
  assert.equal(qualification.bottlenecks[0].outcome, 'detected')
  assert.deepEqual(qualification.recordSelections, [])
  assert.match(diagnostics[1], /Cannot load workflow-supporting-records.json for the aggregate snapshots/)

  await writeFile(recordFile, regeneratedRecords)
  const complete = await adapter.read({}, signal)
  assert.equal(complete.kind, 'available')
  assert.equal(complete.read.selection.workflows[2].stages[1].recordSelections[0].projectionId, 'abandoned-lead')
})

test('record grants are separate from aggregate access and are checked on each in-memory middleware call', async (t) => {
  const { setSession, setCookie } = endpoint(t, undefined, recordOptions)
  const adapter = createWorkflowMockAdapter()
  const request = { selection: payment.selection, pageSize: 1 }
  const first = await adapter.readRecords(request, signal)
  assert.equal(first.kind, 'available')
  assert.ok(first.nextCursor)

  setSession(account({ managerId: 'aggregate-only' }))
  const aggregate = await adapter.read({ snapshotId: payment.selection.snapshotId }, signal)
  assert.equal(aggregate.kind, 'available')
  assert.deepEqual(aggregate.read.selection.workflows.flatMap(({ stages }) =>
    stages.flatMap(({ recordSelections }) => recordSelections)), [])
  assert.deepEqual(await adapter.readRecords({ ...request, cursor: first.nextCursor }, signal), { kind: 'unauthorized' })

  setSession(account({ capabilities: [] }))
  assert.deepEqual(await adapter.readRecords(request, signal), { kind: 'unauthorized' })
  setCookie('')
  assert.deepEqual(await adapter.readRecords(request, signal), { kind: 'unauthenticated' })
})

test('the mock advertises exactly the four validated fixture groups to a record-enabled session', async (t) => {
  endpoint(t, undefined, recordOptions)
  const adapter = createWorkflowMockAdapter()
  const { read } = await adapter.read({}, signal)
  const actual = []
  for (const { id } of read.availableSnapshots) {
    const { read: pinned } = await adapter.read({ snapshotId: id }, signal)
    for (const workflow of pinned.selection.workflows) {
      for (const stage of workflow.stages) {
        for (const descriptor of stage.recordSelections) {
          actual.push({ snapshotId: id, workflowId: workflow.id, stageId: stage.id, resultId: descriptor.resultId,
            populationId: pinned.selection.results[descriptor.resultId].populationId, groupId: descriptor.groupId })
          assert.ok(descriptor.filterKeys.includes('business-time'))
        }
      }
    }
  }
  assert.deepEqual(actual, [complaints.selection, leads.selection, payment.selection, picking.selection])
  const { read: synthetic } = await createWorkflowMockAdapter('display-states').read({}, signal)
  assert.ok(synthetic.selection.workflows.every(({ stages }) => stages.every((stage) => !stage.recordSelections.length)))
})

test('complete record pages reconcile to 14 payment failures and 333 late picks in stable order', async (t) => {
  endpoint(t, undefined, recordOptions)
  const adapter = createWorkflowMockAdapter()
  for (const [projection, count, sort] of [
    [payment, 14, { by: 'business-time', direction: 'asc' }],
    [picking, 333, { by: 'duration-hours', direction: 'desc' }],
  ]) {
    const { read } = await adapter.read({ snapshotId: projection.selection.snapshotId }, signal)
    const { populationId, groupId } = projection.selection
    assert.equal(read.selection.populations[populationId].groups[groupId].value, count)
    const request = { selection: projection.selection, pageSize: 11, sort }
    const rows = []
    let cursor
    do {
      const page = await adapter.readRecords({ ...request, cursor }, signal)
      assert.equal(page.kind, 'available')
      assert.equal(page.authorizedTotal, count)
      assert.equal(page.projectionCoverage, 'full-group')
      assert.equal(page.coverage.status, 'complete')
      rows.push(...page.rows)
      cursor = page.nextCursor
      assert.ok(rows.length <= count)
    } while (cursor)
    assert.equal(rows.length, count)
    assert.equal(new Set(rows.map(({ rowRef }) => rowRef)).size, count)
    const expected = [...projection.rows].sort((a, b) => {
      const primary = sort.by === 'duration-hours' ? b.durationHours - a.durationHours :
        Date.parse(a.events.find(({ code }) => code === 'payment_failed').at) -
        Date.parse(b.events.find(({ code }) => code === 'payment_failed').at)
      return primary || a.rowRef.localeCompare(b.rowRef)
    })
    assert.deepEqual(rows, expected)
  }
})

test('record filters use approved projection codes and exact business time and label limited samples', async (t) => {
  endpoint(t, undefined, recordOptions)
  const adapter = createWorkflowMockAdapter()
  for (const [projection, count] of [[complaints, 1], [leads, 5]]) {
    const response = await adapter.readRecords({ selection: projection.selection }, signal)
    assert.equal(response.kind, 'partial')
    assert.equal(response.projectionCoverage, 'demo-sample')
    assert.equal(response.coverage.status, 'partial')
    assert.equal(response.authorizedTotal, count)
    assert.deepEqual(response.rows, projection.rows.toSorted((a, b) =>
      Date.parse(a.dueAt ?? a.events[1].at) - Date.parse(b.dueAt ?? b.events[1].at) || a.rowRef.localeCompare(b.rowRef)))
    assert.equal(response.nextCursor, null)
  }
  const outcomeCode = payment.rows[0].outcomeCode
  const time = payment.rows[0].events.find(({ code }) => code === 'payment_failed').at
  const filters = { eventCode: 'payment_failed', outcomeCode, from: time }
  const filtered = await adapter.readRecords({ selection: payment.selection, filters }, signal)
  assert.deepEqual(new Set(filtered.rows.map(({ rowRef }) => rowRef)), new Set(payment.rows
    .filter((row) => row.outcomeCode === outcomeCode &&
      Date.parse(row.events.find(({ code }) => code === 'payment_failed').at) >= Date.parse(time))
    .map(({ rowRef }) => rowRef)))
  const empty = await adapter.readRecords({ selection: payment.selection, filters: { from: '2026-10-01T00:00:00+03:30' } }, signal)
  assert.equal(empty.kind, 'empty')
  assert.equal(empty.authorizedTotal, 0)
  assert.deepEqual(empty.rows, [])
})

test('invalid projections, unsupplied groups and cursors bound to another read receive distinct results', async (t) => {
  const { request: rawRequest, setSession } = endpoint(t, undefined, recordOptions)
  const adapter = createWorkflowMockAdapter()
  const selection = picking.selection
  const first = await adapter.readRecords({ selection, pageSize: 1 }, signal)
  for (const overrides of [
    { selection: leads.selection }, { selection: payment.selection }, { pageSize: 2 },
    { selection: { ...selection, snapshotId: leads.selection.snapshotId } },
    { filters: { eventCode: 'picked' } }, { sort: { by: 'row-ref', direction: 'desc' } },
    { cursor: '1.invalid' },
  ]) {
    assert.deepEqual(await adapter.readRecords({ selection, pageSize: 1, cursor: first.nextCursor, ...overrides }, signal),
      { kind: 'conflict' })
  }
  setSession(account({ dashboard: { ...account().dashboard, policyVersion: 'new-policy' } }))
  assert.deepEqual(await adapter.readRecords({ selection, pageSize: 1, cursor: first.nextCursor }, signal), { kind: 'conflict' })
  assert.deepEqual(await adapter.readRecords({ selection: { ...selection, populationId: 'WF1.2:closing' } }, signal),
    { kind: 'invalid' })
  assert.deepEqual(await adapter.readRecords({ selection: { ...selection, resultId: 'WF1.1:daily:late' } }, signal),
    { kind: 'invalid' })
  assert.deepEqual(await adapter.readRecords({ selection, filters: { eventCode: 'reopened' } }, signal), { kind: 'invalid' })
  assert.deepEqual(await adapter.readRecords({ selection: payment.selection, sort: { by: 'duration-hours', direction: 'asc' } }, signal),
    { kind: 'invalid' })
  const unsupported = { ...selection, resultId: 'WF1.2:daily:within-sla', groupId: 'within-sla' }
  assert.deepEqual(await adapter.readRecords({ selection: unsupported }, signal), { kind: 'unavailable' })
  const query = new URLSearchParams({ request: JSON.stringify({ selection: { ...selection, groupId: 'nonsense' } }) })
  assert.equal((await rawRequest(`/records?${query}`)).status, 400)
  query.append('request', '{}')
  assert.equal((await rawRequest(`/records?${query}`)).status, 400)
})

test('record fixture validation rejects private fields, incomplete exports and unknown extra projections', async () => {
  const { snapshots } = JSON.parse(await readFile(fixtureFile, 'utf8'))
  assert.ok(readSupportingFixture(supportingFixture, snapshots))
  for (const change of [
    (fixture) => { fixture.populations[0].rows[0].customerName = 'forbidden' },
    (fixture) => { fixture.populations[1].rows.pop() },
    (fixture) => { fixture.populations.push(fixture.populations[0]) },
    (fixture) => { fixture.populations[0].rows[0].events[0].rawId = 'forbidden' },
  ]) {
    const modified = structuredClone(supportingFixture)
    change(modified)
    assert.equal(readSupportingFixture(modified, snapshots), null)
  }
})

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
    const { id, stages, kpiResultId } = workflow
    const kpi = selection.results[kpiResultId]
    const rule = selection.definitions[kpi.metricId].rule
    const window = selection.populations[kpi.populationId].period
    assert.deepEqual(stages.map((stage) => stage.id), workflowStageIds[id])
    assert.deepEqual(stages.map(({ deadline }) => deadline.hours ?? deadline.kind), deadlines[index])
    assert.deepEqual(stages.map(({ id: stageId }) =>
      selection.definitions['stage.elapsed-median.' + stageId]?.rule.target ?? null), targets[index])
    assert.deepEqual([kpi.metricId, kpi.reading.observation.value, rule.target, rule.warning, rule.critical,
      kpi.evaluation.severity], expected[index])
    assert.equal(window.startDate, id === 'WF3' ? '2026-10-14' : '2026-10-20')
    assert.equal(window.endDate, '2026-10-20')
    assert.ok(stages.every(({ recordSelections }) => recordSelections.length === 0))
  }
  const [wf1, wf2, wf3] = selection.workflows
  const followUp = wf1.stages[4]
  assert.equal(followUp.participation, 'optional')
  assert.equal(followUp.deadline.kind, 'none')
  assert.equal(selection.populations['WF1.5:daily'].groups.completed.availability, 'available')
  assert.equal(selection.populations['WF1.5:closing'], undefined)
  assert.equal(selection.results['WF1.5:sla'], undefined)
  assert.equal(selection.populations['WF1.5:linked-orders'].grain, 'order')
  assert.equal(wf1.stages[3].deadline.kind, 'order-promise')
  assert.equal(wf2.stages[1].participation, 'bypassable')
  assert.equal(selection.populations['WF2.2:closing'].groups.open.availability, 'missing')
  assert.equal(wf3.stages[0].ownership.kind, 'unresolved')
  assert.equal(selection.populations['WF3.2:closing'].groups.abandoned.value, 1_612)
  assert.equal(selection.populations['WF3.2:closing'].groups.open.value, 165)
})

test('dates keep both immutable revisions and filter events after the observation date', async (t) => {
  endpoint(t)
  const adapter = createWorkflowMockAdapter()
  const observationDate = '2026-09-26'
  const revised = (await adapter.read({ observationDate }, signal)).read
  const original = revised.availableSnapshots.find((entry) =>
    entry.observationDate === observationDate && entry.revision === 'original')
  const before = (await adapter.read({ observationDate, snapshotId: original.id }, signal)).read.selection
  const after = revised.selection
  assert.notEqual(before.snapshot.id, after.snapshot.id)
  assert.notEqual(before.provenance.inputsSha256, after.provenance.inputsSha256)
  assert.equal(after.snapshot.revision, 'restated')
  assert.equal(after.snapshot.sourceArrivalCutoff.throughDate, '2026-09-27')
  assert.equal(before.snapshot.eventCutoffExclusive, after.snapshot.eventCutoffExclusive)
  assert.equal(before.results.K_WF2_SLA.reading.observation.availability, 'missing')
  assert.equal(before.results.K_WF2_SLA.evaluation.severity, 'unknown')
  assert.equal(before.populations['WF1.5:daily'].groups.completed.value, null)
  assert.equal(after.results.K_WF2_SLA.reading.observation.value, 94.7)
  assert.equal(after.populations.K_WF2_SLA.groups['within-sla'].value, 18)
  assert.equal(after.populations.K_WF2_SLA.groups.eligible.value, 19)
  assert.deepEqual(before.workflows[2], after.workflows[2])
  assert.equal(after.populations.K_WF2_SLA.period.endDate, observationDate)
  const nextDay = (await adapter.read({ observationDate: '2026-09-27' }, signal)).read.selection
  assert.equal(nextDay.provenance.inputsSha256, after.provenance.inputsSha256)
  assert.notEqual(nextDay.results.K_WF2_SLA.reading.observation.value, after.results.K_WF2_SLA.reading.observation.value)
  assert.equal((await adapter.read({ observationDate: '2026-09-27', snapshotId: original.id }, signal)).kind, 'missing')
  assert.equal((await adapter.read({ snapshotId: original.id }, signal)).read.selection.snapshot.id, original.id)
})

test('synthetic states require explicit selection and keep all assessment dimensions independent', async (t) => {
  endpoint(t)
  const { read } = await createWorkflowMockAdapter('display-states').read({}, signal)
  assert.deepEqual(read.availableSnapshots, [read.selection.snapshot])
  assert.equal(read.selection.provenance.kind, 'synthetic')
  const { workflows: [wf1, wf2, wf3], results, populations } = read.selection
  const picking = wf1.stages[1]
  assert.equal(picking.health.severity, 'warning')
  assert.equal(results.K_WH_PICK_MED.evaluation.severity, 'critical')
  assert.equal(results.K_WH_PICK_12H_PCT.evaluation.severity, 'warning')
  assert.equal(picking.bottlenecks[0].outcome, 'detected')
  assert.deepEqual(picking.bottlenecks[0].conditions, { slow: true, hasOverdue: null })
  assert.equal(picking.signals.value[0].lifecycle, 'ongoing')
  assert.equal(wf1.stages[2].bottlenecks[0].outcome, 'unknown')
  assert.equal(wf1.stages[2].health.severity, 'normal')
  assert.equal(wf2.stages[1].applicability, 'not-applicable')
  assert.equal(wf2.stages[1].health.severity, 'unknown')
  assert.equal(wf3.stages[0].health.severity, 'warning')
  assert.deepEqual(populations['WF3.1:daily'].groups.completed, { availability: 'available', value: 0, freshness: 'stale' })
  assert.deepEqual(results['WF3.1:sla'].reading.observation, {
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

test('adapter validation rejects mixed snapshots, misplaced stages, and invalid or private data', async (t) => {
  const server = endpoint(t)
  const body = await (await server.request()).json()
  assert.ok(readWorkflowResponse(body))
  const invalid = [
    (copy) => { copy.availableSnapshots[0].eventCutoffExclusive = '2026-10-20T19:00:00+03:30' },
    (copy) => { copy.selection.populations['WF1.1:daily'].period.endDate = '2026-10-21' },
    (copy) => { copy.selection.workflows[0].stages[0].id = 'WF3.1' },
    (copy) => { copy.selection.results.K_WF1_SLA.reading.observation.value = 101 },
    (copy) => { copy.selection.workflows[0].stages[0].rows[0].resultId = 'absent' },
    (copy) => { copy.selection.workflows[0].stages[0].health.evidenceRefs = ['K_WF1_SLA'] },
    (copy) => { copy.selection.workflows[0].stages[0].bottlenecks[0].evidenceRefs = ['WF1.2:elapsed-median'] },
    (copy) => { copy.selection.workflows[0].stages[0].bottlenecks[0].outcome = 'suspected' },
    (copy) => { copy.selection.results.K_WF1_SLA.populationId = 'absent' },
    (copy) => { copy.selection.results.K_WF1_SLA.reading.numeratorGroupId = 'absent' },
    (copy) => { copy.selection.workflows[0].stages[0].ownership.managerId = 'private' },
    (copy) => { copy.selection.populations['WF1.1:daily'].records = [{ orderId: 'private' }] },
  ]
  for (const corrupt of invalid) {
    const copy = structuredClone(body)
    corrupt(copy)
    assert.equal(readWorkflowResponse(copy), null)
  }
  assert.equal((await server.request('/records')).status, 403)
})

test('validation accepts each snapshot and rejects inconsistent counts and SLA percentages', async (t) => {
  const server = endpoint(t)
  const latest = await (await server.request()).json()
  const synthetic = await (await server.request('/?scenario=display-states')).json()
  for (const { id } of latest.availableSnapshots) {
    const body = await (await server.request('/?snapshot=' + id)).text()
    assert.ok(readWorkflowResponse(JSON.parse(body)), id)
    assert.doesNotMatch(body, /"(?:managerId|staff_id|customer_id|order_id|lead_id|ticket_id|text_fa|amount_toman)"\s*:/)
  }
  assert.ok(readWorkflowResponse(synthetic))

  const invalid = {
    'overdue exceeds open': ({ populations }) => { populations['WF1.2:closing'].groups.overdue.value = 9999 },
    'within SLA exceeds eligible': ({ populations }) => { populations.K_WF1_SLA.groups['within-sla'].value = 9999 },
    'workflow result exceeds SQL precision': ({ results }) => { results.K_WF1_SLA.reading.observation.value += 0.01 },
    'workflow percentage has a different numerator': ({ results }) => { results.K_WF1_SLA.reading.observation.value = 1 },
    'stage percentage has a different numerator': ({ results }) => { results['WF1.2:sla'].reading.observation.value = 1 },
    'empty eligible population has a percentage': ({ results, populations }) => {
      populations['WF1.2:daily'].groups.eligible.value = 0
      populations['WF1.2:daily'].groups['within-sla'].value = 0
      results['WF1.2:sla'].reading.observation.value = 0
    },
  }
  for (const [name, corrupt] of Object.entries(invalid)) {
    const copy = structuredClone(latest)
    corrupt(copy.selection)
    assert.equal(readWorkflowResponse(copy), null, name)
  }
  const copy = structuredClone(latest)
  const { results, populations } = copy.selection
  const official = populations.K_WF1_SLA.groups
  const stage = populations['WF1.2:daily'].groups
  const stock = populations['WF1.2:closing'].groups
  const measure = (value, availability = 'available') => ({ availability, value })
  official['within-sla'] = measure(1)
  official.eligible = measure(16)
  results.K_WF1_SLA.reading.observation = measure(6.3)
  stock.open = measure(0)
  stock.overdue = measure(0, 'partial')
  stage['within-sla'] = measure(1, 'partial')
  stage.eligible = measure(3, 'partial')
  const stageRate = results['WF1.2:sla'].reading
  stageRate.observation = measure(100 / 3, 'partial')
  assert.ok(readWorkflowResponse(copy), 'SQL rounds a tie up and the partial stage keeps its full ratio')
  stage['within-sla'] = measure(0)
  stageRate.observation = measure(0)
  assert.ok(readWorkflowResponse(copy), 'zero percent with a positive eligible population')
  stageRate.observation = measure(null, 'partial')
  assert.ok(readWorkflowResponse(copy), 'a partial percentage may be null even when counts are present')
  stock.open = measure(null, 'missing')
  stock.overdue = measure(2, 'partial')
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
  assert.equal(isFileLoadingAllowed(config, supportingFixtureFile), false)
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
  invalid.snapshots[0].results.K_WF1_SLA.reading.observation.value = 1
  const marker = 'fixture-content-must-stay-private'
  invalid.scenarios['display-states'].provenance.scenario = marker
  mockAccountFetch(t)

  for (const [content, diagnostic] of [[null, 'Cannot read'], [`{"${marker}":`, 'invalid JSON'],
    [JSON.stringify(invalid), 'does not match the consumption contract']]) {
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
  for (const marker of [workflowMockPath, 'arka-workflow-', 'synthetic-display-states', 'wc-06.2-r6.2-r3-reference-v2',
    'workflow-reference-data', 'workflow-supporting-records', 'limited-demo-sample', payment.rows[0].rowRef]) {
    assert.ok(contents.every((source) => !source.includes(marker)), marker)
  }
})
