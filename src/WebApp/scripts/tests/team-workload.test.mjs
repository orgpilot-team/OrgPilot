import assert from 'node:assert/strict'
import { test } from 'node:test'
import fixture from '../../src/features/dashboard/fixtures/team-workload-reference-data.json' with { type: 'json' }
import { fetchScopedDashboard, fetchScopedDashboardRoot } from '../../src/features/dashboard/analytics/scoped-dashboard-api.ts'
import { mockEndpoint, rootRequest } from './dashboard-root-test-support.mjs'

const teamCounts = { T_ENT: 4, T_DIG: 3, T_WH: 5, T_SHP: 4, T_RSP: 5, T_CMP: 3, T_MKT: 2 }
const signal = new AbortController().signal

function account(managerId, scopeId, managedScopeType = 'team', children = []) {
  const role = { team: 'teamSupervisor', unit: 'unitManager', organization: 'seniorManager' }[managedScopeType]
  return {
    managerId, canManageAccounts: false, antiforgeryToken: 'test-token', pageAccess: 'authorized',
    capabilities: ['dashboard'], dashboard: {
      role, managedScopeType, scopeId, organizationVersion: fixture.organizationVersions[0],
      policyVersion: 'manager-read-projections-v1', snapshotId: 'account-projection',
      visibleScopes: [{ id: scopeId, parentId: null }, ...children.map((id) => ({ id, parentId: scopeId }))],
    },
  }
}

test('all seven authenticated Team roots return only the two approved member fields on the root snapshot', async (t) => {
  const endpoint = mockEndpoint(t, null)
  let memberCount = 0
  for (const [scopeId, count] of Object.entries(teamCounts)) {
    const session = account(fixture.supervisors[scopeId], scopeId)
    endpoint.setSession(session)
    const root = await fetchScopedDashboardRoot(signal, rootRequest(session))
    assert.equal(root.kind, 'available', scopeId)
    assert.equal(root.workload.kind, 'available')
    assert.equal(root.workload.rows.length, count)
    const selected = fixture.snapshots.find(({ snapshotId }) => snapshotId === root.snapshot.snapshotId)
    assert.deepEqual(root.workload.rows, selected.workloads[scopeId])
    assert.equal(Object.hasOwn(root.data, 'workload'), false)
    for (const member of root.workload.rows) {
      assert.deepEqual(Object.keys(member).sort(), ['member_id', 'open_tasks'])
    }
    memberCount += root.workload.rows.length
  }
  assert.equal(memberCount, 26)
})

test('Q11 and other non-supervisor requests preserve aggregate access without disclosing members', async (t) => {
  const operations = account('M03', 'U_OPS', 'unit', ['T_WH', 'T_SHP'])
  const endpoint = mockEndpoint(t, operations)
  const request = rootRequest(operations)
  const root = await fetchScopedDashboardRoot(signal, request)
  assert.equal(root.kind, 'available')
  assert.equal(Object.hasOwn(root, 'workload'), false)
  const query = new URLSearchParams({
    scope: 'T_WH', date: root.snapshot.referenceDate, snapshot: root.snapshot.snapshotId,
  })
  const warehouse = await endpoint.get('?' + query)
  assert.equal(warehouse.status, 200)
  const aggregate = await warehouse.json()
  assert.equal(Object.hasOwn(aggregate, 'workload'), false)
  assert.equal(Object.hasOwn(aggregate.data, 'workload'), false)
  assert.equal(aggregate.data.metrics.length, 6)
  assert.doesNotMatch(JSON.stringify(aggregate), /"member_id"|"open_tasks"/)
  assert.equal((await endpoint.get('?' + new URLSearchParams({ ...Object.fromEntries(query), snapshot: 'stale' }))).status, 409)

  endpoint.setSession(account('M01', 'ORG', 'organization', ['U_OPS']))
  const senior = await endpoint.get()
  assert.equal(senior.status, 200)
  assert.equal(Object.hasOwn(await senior.json(), 'workload'), false)
  assert.equal((await endpoint.get('?' + query)).status, 403)

  endpoint.setSession(account('M08', 'T_SHP'))
  assert.equal((await endpoint.get('?' + query)).status, 403)
  const administrator = {
    managerId: null, pageAccess: 'forbidden', canManageAccounts: true,
    antiforgeryToken: 'test-token', capabilities: [], dashboard: null,
  }
  endpoint.setSession(administrator)
  assert.equal((await endpoint.get()).status, 403)
  endpoint.clearCookie()
  assert.equal((await endpoint.get()).status, 401)
})

test('workload fails closed for an unproven current roster, policy or direct supervisor', async (t) => {
  const warehouse = account('M07', 'T_WH')
  const endpoint = mockEndpoint(t, warehouse)

  for (const [changes, expected] of [
    [{ organizationVersion: 'unverifiable-revision' }, { kind: 'unavailable' }],
    [{ policyVersion: 'unrecognized' }, undefined],
    [{}, { kind: 'available', rows: fixture.snapshots.at(-2).workloads.T_WH }],
  ]) {
    const session = { ...warehouse, dashboard: { ...warehouse.dashboard, ...changes } }
    endpoint.setSession(session)
    const root = await fetchScopedDashboardRoot(signal, rootRequest(session))
    assert.equal(root.kind, 'available')
    assert.deepEqual(root.workload, expected)
  }
  const reassigned = account('M08', 'T_WH')
  endpoint.setSession(reassigned)
  const root = await fetchScopedDashboardRoot(signal, rootRequest(reassigned))
  assert.equal(root.kind, 'available')
  assert.equal(Object.hasOwn(root, 'workload'), false)
  assert.deepEqual(await fetchScopedDashboardRoot(signal, rootRequest(warehouse)), { kind: 'forbidden' })
})

test('workload follows the selected snapshot cutoff and excludes Marketplace before activation', async (t) => {
  const warehouse = account('M07', 'T_WH')
  const endpoint = mockEndpoint(t, warehouse)
  const date = '2026-09-26'
  const before = await fetchScopedDashboardRoot(signal, rootRequest(warehouse, date, true))
  const restated = await fetchScopedDashboardRoot(signal, rootRequest(warehouse, date))
  assert.equal(before.snapshot.dataCutoff, date)
  assert.equal(restated.snapshot.dataCutoff, '2026-09-30')
  assert.equal(restated.snapshot.referenceDate, date)
  assert.notDeepEqual(restated.workload.rows, before.workload.rows)
  assert.ok(before.workload.rows.some(({ open_tasks }) => open_tasks === 0))
  assert.ok(!restated.referenceDates.includes('2026-10-12'))

  const marketplace = account('M11', 'T_MKT')
  endpoint.setSession(marketplace)
  assert.equal((await endpoint.get('?date=2026-10-04')).status, 404)
  const active = await fetchScopedDashboardRoot(signal, rootRequest(marketplace, '2026-10-05'))
  assert.deepEqual(active.referenceDates, ['2026-10-20', '2026-10-05'])
  assert.deepEqual(active.workload.rows.map(({ member_id }) => member_id), ['E25', 'E26'])
})

test('the client distinguishes unavailable data and empty rosters from malformed or leaked workload', async (t) => {
  const session = account('M07', 'T_WH')
  const endpoint = mockEndpoint(t, session)
  const wire = await (await endpoint.get()).json()
  const request = rootRequest(session)
  for (const valid of [{ kind: 'unavailable' }, { kind: 'available', rows: [] }]) {
    endpoint.fetch.mock.mockImplementation(async () => Response.json({ ...wire, workload: valid }))
    const result = await fetchScopedDashboardRoot(signal, request)
    assert.equal(result.kind, 'available')
    assert.deepEqual(result.workload, valid)
  }

  const member = { member_id: 'E08', open_tasks: 0 }
  for (const invalid of [
    { kind: 'unavailable', rows: [] }, { kind: 'available', rows: [member, member] },
    { kind: 'available', rows: [{ ...member, member_id: 'E09' }, member] },
    ...[-1, 1.5, '0', null].map((open_tasks) => ({ kind: 'available', rows: [{ ...member, open_tasks }] })),
    { kind: 'available', rows: [{ ...member, name: 'unexpected' }] },
  ]) {
    endpoint.fetch.mock.mockImplementation(async () => Response.json({ ...wire, workload: invalid }))
    assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'error' })
  }
  const workload = wire.workload
  endpoint.fetch.mock.mockImplementation(async () => Response.json({ ...wire, scope: { ...wire.scope, acceptsChildren: true } }))
  assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'error' })
  endpoint.fetch.mock.mockImplementation(async () => Response.json({ ...wire, workload: undefined, data: { ...wire.data, workload } }))
  assert.deepEqual(await fetchScopedDashboardRoot(signal, request), { kind: 'error' })
  endpoint.fetch.mock.mockImplementation(async () => Response.json(wire))
  assert.deepEqual(await fetchScopedDashboard(signal, { ...request, snapshot: wire.snapshot }), { kind: 'error' })
})
