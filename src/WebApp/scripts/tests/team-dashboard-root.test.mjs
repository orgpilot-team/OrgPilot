import assert from 'node:assert/strict'
import { test } from 'node:test'
import reference from '../../src/features/dashboard/fixtures/scoped-reference-data.json' with { type: 'json' }
import { currentScopedResult, fetchScopedDashboard, fetchScopedDashboardRoot }
  from '../../src/features/dashboard/analytics/scoped-dashboard-api.ts'
import { mockEndpoint, rootRequest } from './dashboard-root-test-support.mjs'

const teams = [
  ['M05', 'T_ENT', 5],
  ['M06', 'T_DIG', 4],
  ['M07', 'T_WH', 6],
  ['M08', 'T_SHP', 4],
  ['M09', 'T_RSP', 6],
  ['M10', 'T_CMP', 5],
  ['M11', 'T_MKT', 3],
]
const lateDate = '2026-09-26'
const activationDate = '2026-10-05'
const signal = new AbortController().signal

function account(managerId, scopeId) {
  return {
    managerId, canManageAccounts: false, antiforgeryToken: 'test-token', pageAccess: 'authorized',
    capabilities: ['dashboard'], dashboard: {
      role: 'teamSupervisor', managedScopeType: 'team', scopeId, visibleScopes: [{ id: scopeId, parentId: null }],
      organizationVersion: 'org-v1', policyVersion: 'policy-v1', snapshotId: 'account-projection',
    },
  }
}

function metric(root, id) {
  const found = root.data.metrics.find((item) => item.id === id)
  assert.ok(found, id)
  return found
}

test('all seven Team supervisors receive the exact 33 direct KPIs in their own root responses', async (t) => {
  const endpoint = mockEndpoint(t, null)
  const latest = reference.history.at(-1)
  for (const [managerId, scopeId, count] of teams) {
    const session = account(managerId, scopeId)
    endpoint.setSession(session)
    const result = await fetchScopedDashboardRoot(signal, rootRequest(session))
    assert.equal(result.kind, 'available', managerId)
    const fixtureScope = reference.organization.find(({ id }) => id === scopeId)
    assert.deepEqual(result.scope, { id: scopeId, name: fixtureScope.name, acceptsChildren: false })
    assert.equal(result.snapshot.referenceDate, latest.date)
    assert.equal(result.snapshot.snapshotId, 'arka-reference-090-090')
    assert.equal(result.referenceDates[0], latest.date)
    assert.deepEqual(result.data.children, [])
    const definitions = Object.entries(reference.definitions).filter(([, definition]) => definition.scopeId === scopeId)
    assert.equal(definitions.length, count)
    assert.deepEqual(result.data.metrics.map(({ id }) => id), definitions.map(([id]) => id))
    for (const [id, definition] of definitions) {
      const { unit, window, reference: value, evaluation, series } = metric(result, id)
      assert.equal(unit, definition.unit === '%' ? 'درصد' : definition.unit)
      assert.equal(window, definition.window)
      assert.deepEqual(value, { status: 'available', value: latest.values[id] })
      if (definition.rule === 'info') assert.deepEqual(evaluation,
        { kind: 'informational', direction: definition.direction, status: null })
      assert.deepEqual(series.map(({ range }) => range), [7, 14, 30, 0])
      for (const { rows } of series) {
        assert.equal(rows.at(-1).date, latest.date)
        assert.deepEqual(rows.at(-1).current, value)
      }
    }
  }
  const response = await endpoint.get()
  assert.equal(response.headers.get('Cache-Control'), 'no-store')
  const body = await response.json()
  assert.equal(body.sections, undefined)
  assert.ok(body.dates.every((date) => date.support === undefined && date.unitIds === undefined))
})

test('Team roots deny sibling, parent and organization reads even when scope links are overbroad', async (t) => {
  const session = account('M07', 'T_WH')
  const disallowed = ['T_SHP', 'U_OPS', 'ORG']
  session.dashboard.visibleScopes.push(...disallowed.map((id) => ({ id, parentId: 'T_WH' })))
  const endpoint = mockEndpoint(t, session)
  const request = rootRequest(session)
  const root = await fetchScopedDashboardRoot(signal, request)
  assert.equal(root.kind, 'available')
  assert.deepEqual(root.data.children, [])

  for (const scopeId of disallowed) {
    assert.deepEqual(await fetchScopedDashboard(signal, { ...request, scopeId, snapshot: root.snapshot }),
      { kind: 'forbidden' })
    assert.equal((await endpoint.get('?scope=' + scopeId)).status, 403)
  }
  assert.equal((await endpoint.get('?scope=T_WH&date=2026-10-20&snapshot=arka-reference-090-090')).status, 400)
  assert.equal((await endpoint.get('?snapshot=arka-reference-090-090')).status, 400)

  for (const invalid of [
    { ...session, capabilities: ['home'] },
    { ...session, dashboard: { ...session.dashboard, visibleScopes: [] } },
    { ...session, dashboard: { ...session.dashboard, role: 'unitManager' } },
    account('M07', 'U_OPS'),
  ]) {
    endpoint.setSession(invalid)
    assert.equal((await endpoint.get()).status, 403)
  }

  endpoint.setSession(account('M08', 'T_SHP'))
  assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'forbidden' })
  endpoint.setSession({ ...session, managerId: 'other-supervisor' })
  assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'forbidden' })
  endpoint.setSession(session)
  endpoint.clearCookie()
  assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'unauthenticated' })
})

test('the Marketplace root exposes dates and history from its effective date only', async (t) => {
  const session = account('M11', 'T_MKT')
  const endpoint = mockEndpoint(t, session)
  assert.equal((await endpoint.get('?date=2026-10-04')).status, 404)
  assert.deepEqual(await fetchScopedDashboardRoot(signal, rootRequest(session, '2026-10-04')), { kind: 'unavailable' })
  const root = await fetchScopedDashboardRoot(signal, rootRequest(session, activationDate))
  assert.equal(root.kind, 'available')
  assert.deepEqual(root.referenceDates, ['2026-10-20', activationDate])
  assert.equal(root.snapshot.referenceDate, activationDate)
  assert.equal(root.data.historyStart, activationDate)
  assert.equal(metric(root, 'K_MKT_ORDERS').reference.value, '36')
  for (const { series } of root.data.metrics) {
    assert.ok(series.every(({ rows, hasPrevious }) =>
      rows.length === 1 && rows[0].date === activationDate && !hasPrevious))
  }
})

test('Team roots preserve day 66 restatement metadata and the IN06 threshold revision', async (t) => {
  const session = account('M09', 'T_RSP')
  mockEndpoint(t, session)
  const before = await fetchScopedDashboardRoot(signal, rootRequest(session, lateDate, true))
  const after = await fetchScopedDashboardRoot(signal, rootRequest(session, lateDate))
  const latest = await fetchScopedDashboardRoot(signal, rootRequest(session))
  for (const result of [before, after, latest]) assert.equal(result.kind, 'available')
  assert.equal(before.snapshot.snapshotId, 'arka-reference-066-066')
  assert.equal(before.correctionArrivalDate, null)
  assert.deepEqual(before.data.correctedMetricIds, [])
  assert.deepEqual(metric(before, 'K_RSP_FRT_2H_PCT').reference, { status: 'missing-source', value: null })
  assert.deepEqual(after.snapshot, {
    referenceDate: lateDate, dataCutoff: '2026-09-30', revisionMorning: '2026-10-01', snapshotId: 'arka-reference-066-070',
  })
  assert.equal(after.correctionArrivalDate, '2026-09-27')
  assert.deepEqual(after.data.correctedMetricIds,
    ['K_RSP_FRT_MED', 'K_RSP_FRT_2H_PCT', 'K_RSP_TICKETS', 'K_RSP_BACKLOG', 'K_RSP_CSAT'])
  assert.deepEqual(metric(after, 'K_RSP_FRT_2H_PCT').reference, { status: 'available', value: '0.0' })
  assert.equal(metric(after, 'K_RSP_FRT_MED').evaluation.warning, 3)
  assert.equal(metric(latest, 'K_RSP_FRT_MED').evaluation.warning, 4)
})

test('the shared root reader keeps signed decimals and rejects inconsistent, conflicting and superseded reads', async (t) => {
  const session = account('M05', 'T_ENT')
  const endpoint = mockEndpoint(t, session)
  const request = rootRequest(session)
  const wire = await (await endpoint.get()).json()
  const metric = wire.data.metrics.find(({ id }) => id === 'K_ENT_CONTRACT_MTD')
  metric.reference = { status: 'available', value: '-15.40' }
  for (const { rows } of metric.series) rows.at(-1).current = metric.reference
  endpoint.fetch.mock.mockImplementation(async () => Response.json(wire))
  const result = await fetchScopedDashboardRoot(signal, request)
  assert.equal(result.kind, 'available')
  assert.deepEqual(result.data.metrics.find(({ id }) => id === metric.id).reference, metric.reference)
  const read = { request, attempt: 0, result }
  assert.equal(currentScopedResult(request, 0, read), result)
  assert.equal(currentScopedResult(rootRequest(session, lateDate), 0, read), undefined)
  assert.equal(currentScopedResult(request, 1, read), undefined)

  endpoint.fetch.mock.mockImplementation(async () => Response.json({
    ...wire, snapshot: { ...wire.snapshot, snapshotId: 'different-snapshot' },
  }))
  assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'error' })
  endpoint.fetch.mock.mockImplementation(async () => new Response(null, { status: 409 }))
  assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'conflict' })

  const controller = new AbortController()
  let finish
  endpoint.fetch.mock.mockImplementation(() => new Promise((resolve) => { finish = resolve }))
  const pending = fetchScopedDashboardRoot(controller.signal, request)
  controller.abort()
  finish(Response.json(wire))
  await assert.rejects(pending, { name: 'AbortError' })
})
