import assert from 'node:assert/strict'
import { test } from 'node:test'
import { currentScopedResult, fetchScopedDashboard, fetchScopedDashboardRoot as fetchUnitDashboard }
  from '../../src/features/dashboard/analytics/scoped-dashboard-api.ts'
import { mockEndpoint, rootRequest } from './dashboard-root-test-support.mjs'

const lateDate = '2026-09-26'
const activationDate = '2026-10-05'
const unitKpis = {
  U_SAL: { K_SAL_B2C_REV: '576.3', K_SAL_CONV: '2.42', K_SAL_PAYFAIL: '4.39' },
  U_OPS: { K_OPS_ONTIME: '89.0', K_OPS_PICK_MED: '2.96' },
  U_SUP: { K_SUP_FRT_MED: '2.52', K_SUP_CSAT: '4.29', K_SUP_TICKETS: '73', K_SUP_BACKLOG: '52' },
}

function account(scopeId, ...childIds) {
  return {
    managerId: 'test-manager', canManageAccounts: false, antiforgeryToken: 'test-token', pageAccess: 'authorized',
    capabilities: ['dashboard'], dashboard: {
      role: 'unitManager', managedScopeType: 'unit', scopeId,
      visibleScopes: [{ id: scopeId, parentId: null }, ...childIds.map((id) => ({ id, parentId: scopeId }))],
      organizationVersion: 'org-v1', policyVersion: 'policy-v1', snapshotId: 'account-projection',
    },
  }
}

test('the Unit root uses the active account and returns its direct KPI set', async (t) => {
  const endpoint = mockEndpoint(t, null)
  const signal = new AbortController().signal
  const scopes = [
    account('U_SAL', 'T_ENT', 'T_DIG', 'T_MKT'), account('U_OPS', 'T_WH', 'T_SHP'), account('U_SUP', 'T_RSP', 'T_CMP'),
  ]

  for (const session of scopes) {
    endpoint.setSession(session)
    const request = rootRequest(session)
    const data = await fetchUnitDashboard(signal, request)
    assert.equal(data.kind, 'available')
    assert.equal(data.scope.id, request.scopeId)
    assert.notEqual(data.scope.name, data.scope.id)
    assert.equal(data.snapshot.snapshotId, 'arka-reference-090-090')
    assert.equal(data.referenceDates.length, 10)
    assert.equal(data.referenceDates[0], data.snapshot.referenceDate)
    assert.deepEqual(Object.fromEntries(data.data.metrics.map(({ id, reference }) => [id, reference.value])), unitKpis[request.scopeId])
    assert.deepEqual(new Set(data.data.children.map(({ id }) => id)), new Set(session.dashboard.visibleScopes.slice(1).map(({ id }) => id)))
    for (const { reference, series, evaluation } of data.data.metrics) {
      assert.ok(evaluation.status)
      assert.deepEqual(series.map(({ range }) => range), [7, 14, 30, 0])
      assert.ok(series.every(({ rows }) => rows.at(-1).date === data.snapshot.referenceDate))
      assert.ok(series.every(({ rows }) => rows.at(-1).current.value === reference.value))
    }
  }
  const response = await endpoint.get()
  assert.equal(response.headers.get('Cache-Control'), 'no-store')
  const body = await response.json()
  assert.equal(body.sections, undefined)
  assert.ok(body.dates.every((snapshot) => snapshot.support === undefined && snapshot.unitIds === undefined))
})

test('the mock denies ungranted scope and accounts without an authorized Unit session', async (t) => {
  const sales = account('U_SAL', 'T_ENT')
  const endpoint = mockEndpoint(t, sales)
  const signal = new AbortController().signal
  const request = rootRequest(sales)
  const root = await fetchUnitDashboard(signal, request)
  assert.equal(root.kind, 'available')
  assert.deepEqual(root.data.children.map(({ id }) => id), ['T_ENT'])
  for (const scopeId of ['U_OPS', 'T_WH', 'T_DIG', 'ORG']) {
    assert.deepEqual(await fetchScopedDashboard(signal, { ...request, scopeId, snapshot: root.snapshot }), { kind: 'forbidden' })
  }
  assert.equal((await endpoint.get('?scope=U_SAL&date=2026-10-20&snapshot=arka-reference-090-090')).status, 400)

  endpoint.setSession(account('U_OPS', 'T_WH'))
  assert.deepEqual(await fetchUnitDashboard(signal, request), { kind: 'forbidden' })
  endpoint.setSession({ ...sales, capabilities: ['home'] })
  assert.deepEqual(await fetchUnitDashboard(signal, request), { kind: 'forbidden' })
  endpoint.setSession({ ...sales, dashboard: { ...sales.dashboard, role: 'teamSupervisor', managedScopeType: 'team' } })
  assert.deepEqual(await fetchUnitDashboard(signal, request), { kind: 'forbidden' })
  endpoint.setSession(null)
  assert.deepEqual(await fetchUnitDashboard(signal, request), { kind: 'unauthenticated' })
  endpoint.setSession(sales)
  endpoint.clearCookie()
  assert.deepEqual(await fetchUnitDashboard(signal, request), { kind: 'unauthenticated' })
})

test('Unit sessions read only their authorized Team KPI population on the pinned snapshot', async (t) => {
  const endpoint = mockEndpoint(t, null)
  const signal = new AbortController().signal
  for (const [unit, teams] of [
    ['U_SAL', { T_ENT: 5, T_DIG: 4, T_MKT: 3 }],
    ['U_OPS', { T_WH: 6, T_SHP: 4 }],
    ['U_SUP', { T_RSP: 6, T_CMP: 5 }],
  ]) {
    const session = account(unit, ...Object.keys(teams))
    endpoint.setSession(session)
    const request = rootRequest(session)
    const root = await fetchUnitDashboard(signal, request)
    assert.equal(root.kind, 'available')
    for (const [scopeId, count] of Object.entries(teams)) {
      const child = await fetchScopedDashboard(signal, { ...request, scopeId, snapshot: root.snapshot })
      assert.equal(child.kind, 'available', scopeId)
      assert.equal(child.data.metrics.length, count, scopeId)
      assert.deepEqual(child.data.children, [])
      assert.ok(child.data.metrics.every(({ series }) => series.every(({ rows }) =>
        rows.at(-1).date === root.snapshot.referenceDate)))
    }
    const otherScope = unit === 'U_SUP' ? 'T_WH' : 'T_RSP'
    assert.deepEqual(await fetchScopedDashboard(signal, { ...request, scopeId: otherScope, snapshot: root.snapshot }),
      { kind: 'forbidden' })
  }
})

test('historical roots and children use the same snapshot and effective scope', async (t) => {
  const sales = account('U_SAL', 'T_ENT', 'T_MKT')
  const endpoint = mockEndpoint(t, sales)
  const signal = new AbortController().signal
  const earlier = await fetchUnitDashboard(signal, rootRequest(sales, '2026-10-04'))
  assert.equal(earlier.kind, 'available')
  assert.deepEqual(earlier.data.children.map(({ id }) => id), ['T_ENT'])
  const marketplace = { ...rootRequest(sales), scopeId: 'T_MKT', snapshot: earlier.snapshot }
  assert.equal((await fetchScopedDashboard(signal, marketplace)).kind, 'inactive')

  const activeRequest = rootRequest(sales, activationDate)
  const active = await fetchUnitDashboard(signal, activeRequest)
  assert.equal(active.kind, 'available')
  assert.ok(active.data.children.some(({ id }) => id === 'T_MKT'))
  assert.equal(active.data.metrics[0].series.find(({ range }) => range === 30).hasPrevious, false)
  const staleSnapshot = { ...active.snapshot, snapshotId: earlier.snapshot.snapshotId }
  assert.equal((await fetchScopedDashboard(signal, { ...marketplace, snapshot: staleSnapshot })).kind, 'conflict')
  const refreshed = await fetchUnitDashboard(signal, activeRequest)
  assert.equal(refreshed.kind, 'available')
  const child = await fetchScopedDashboard(signal, { ...marketplace, snapshot: refreshed.snapshot })
  assert.equal(child.kind, 'available')
  assert.deepEqual(child.data.metrics.map(({ id }) => id), ['K_MKT_ORDERS', 'K_MKT_REV', 'K_TASK_OVERDUE_T_MKT'])
  assert.equal(child.data.historyStart, activationDate)
  assert.ok(child.data.metrics.every(({ series }) => series.every(({ rows, hasPrevious }) =>
    rows.length === 1 && rows[0].date === activationDate && !hasPrevious)))
  assert.equal((await fetchUnitDashboard(signal, rootRequest(sales, '2026-10-21'))).kind, 'unavailable')

  const support = account('U_SUP', 'T_RSP')
  endpoint.setSession(support)
  const before = await fetchUnitDashboard(signal, rootRequest(support, lateDate, true))
  const after = await fetchUnitDashboard(signal, rootRequest(support, lateDate))
  assert.equal(before.kind, 'available')
  assert.equal(after.kind, 'available')
  assert.equal(before.referenceDates[0], lateDate)
  assert.equal(before.snapshot.snapshotId, 'arka-reference-066-066')
  assert.equal(before.correctionArrivalDate, null)
  assert.deepEqual(after.snapshot, {
    referenceDate: lateDate, snapshotId: 'arka-reference-066-070', dataCutoff: '2026-09-30', revisionMorning: '2026-10-01',
  })
  assert.deepEqual(before.data.correctedMetricIds, [])
  assert.ok(before.data.metrics.every(({ reference }) => reference.status === 'missing-source' && reference.value === null))
  assert.deepEqual(after.data.correctedMetricIds, Object.keys(unitKpis.U_SUP))
  assert.equal(after.correctionArrivalDate, '2026-09-27')
  assert.equal(after.data.metrics.find(({ id }) => id === 'K_SUP_CSAT').reference.value, '3.84')
})

test('the Unit reader validates the scope and date context and rejects obsolete reads', async (t) => {
  const operations = account('U_OPS')
  const endpoint = mockEndpoint(t, operations)
  const date = '2026-07-23'
  const request = rootRequest(operations, date)
  const controller = new AbortController()
  const wire = await (await endpoint.get('?date=' + date)).json()
  const firstDay = await fetchUnitDashboard(controller.signal, request)
  assert.equal(firstDay.kind, 'available')
  assert.deepEqual(firstDay.data.metrics[0].reference, { status: 'not-computable', value: null })
  const sales = account('U_SAL')
  endpoint.setSession(sales)
  const salesWire = await (await endpoint.get('?date=' + date)).json()

  for (const changed of [
    { scope: { ...wire.scope, id: 'U_SAL' } },
    { snapshot: { ...wire.snapshot, snapshotId: 'other-snapshot' } },
    { dates: [...wire.dates].reverse() },
    { beforeArrival: true },
    { correctionArrivalDate: date },
  ]) {
    endpoint.fetch.mock.mockImplementation(async () => Response.json({ ...wire, ...changed }))
    assert.equal((await fetchUnitDashboard(controller.signal, request)).kind, 'error')
  }
  endpoint.fetch.mock.mockImplementation(async () => Response.json(wire))
  assert.equal((await fetchUnitDashboard(controller.signal, { ...request, date: activationDate })).kind, 'error')
  assert.equal((await fetchUnitDashboard(controller.signal, { ...request, authorizationKey: 'new-context' })).kind, 'forbidden')

  for (const reference of [
    { status: 'available', value: '0.0' }, { status: 'available', value: '-15.4' }, { status: 'unavailable', value: null },
  ]) {
    const adjusted = structuredClone(salesWire)
    const metric = adjusted.data.metrics[0]
    metric.reference = reference
    for (const { rows } of metric.series) rows.at(-1).current = reference
    endpoint.fetch.mock.mockImplementation(async () => Response.json(adjusted))
    const result = await fetchUnitDashboard(controller.signal, rootRequest(sales, date))
    assert.equal(result.kind, 'available')
    assert.deepEqual(result.data.metrics[0].reference, reference)
  }

  const read = { request, attempt: 0, result: firstDay }
  assert.equal(currentScopedResult(request, 0, read), firstDay)
  assert.equal(currentScopedResult(rootRequest(operations, activationDate), 0, read), undefined)
  assert.equal(currentScopedResult(request, 1, read), undefined)

  let finish
  endpoint.fetch.mock.mockImplementation(() => new Promise((resolve) => { finish = resolve }))
  const pending = fetchUnitDashboard(controller.signal, request)
  controller.abort()
  finish(Response.json(wire))
  await assert.rejects(pending, { name: 'AbortError' })
})
