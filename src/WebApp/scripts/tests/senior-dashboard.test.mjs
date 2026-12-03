import assert from 'node:assert/strict'
import { test } from 'node:test'
import { mockDashboardAnalytics } from '../../src/features/dashboard/fixtures/mock-dashboard-analytics.ts'
import reference from '../../src/features/dashboard/fixtures/reference-data.json' with { type: 'json' }
import { readSeniorDashboardFixture } from '../../src/features/dashboard/fixtures/senior-dashboard-data.ts'
import { fetchSeniorDashboardMock } from '../../src/features/dashboard/senior/senior-dashboard-api.ts'
import { dashboardMockPath } from '../../src/features/dashboard/analytics/dashboard-mock-contract.ts'
import { amount, fullDate, missingKpiLabel, shortDate } from '../../src/features/dashboard/analytics/dashboard-format.ts'
import { dashboardAccessKey } from '../../src/shared/session/account-session.ts'

const firstDate = '2026-07-23'
const affectedDate = '2026-09-26'
const unitIds = ['U_SAL', 'U_OPS', 'U_SUP']
const session = {
  managerId: 'M01', canManageAccounts: false, antiforgeryToken: 'test-token', pageAccess: 'authorized',
  capabilities: ['dashboard'],
  dashboard: {
    role: 'seniorManager', managedScopeType: 'organization', scopeId: 'ORG', scopeDisplayName: 'Arka',
    organizationVersion: 'org-v1', policyVersion: 'policy-v1', snapshotId: 'account-projection',
    visibleScopes: [{ id: 'ORG', parentId: null }, ...unitIds.map((id) => ({ id, parentId: 'ORG' }))],
  },
}
const authorizationKey = dashboardAccessKey(session)
const summaryFields = {
  K_ORG_NET_REV: ['financial', 'revenue'],
  K_ORG_REV_MTD_ATTAIN: ['financial', 'attainment'],
  K_ORG_ORDERS: ['financial', 'orders'],
  K_ORG_ONTIME: ['operational', 'delivery'],
  K_ORG_CSAT: ['operational', 'csat'],
  K_ORG_FRT_MED: ['operational', 'responseTime'],
}

function fixture(date, beforeArrival = false) {
  return readSeniorDashboardFixture(date, beforeArrival, new Set(unitIds))
}

function metric(response, id) {
  return response.sections.trend.metrics.find((entry) => entry.id === id)
}

function wire(date, beforeArrival = false) {
  const data = fixture(date, beforeArrival)
  assert.ok(data)
  return structuredClone({ source: 'development-mock', authorizationKey, scopeId: 'ORG', beforeArrival, ...data })
}

async function read(t, body, { date, beforeArrival = false, expectedKey = authorizationKey } = {}) {
  const request = t.mock.method(globalThis, 'fetch', async () => Response.json(body))
  try {
    return await fetchSeniorDashboardMock(new AbortController().signal, expectedKey, date, beforeArrival)
  } finally {
    request.mock.restore()
  }
}

test('fixture keeps ten selectable dates and a separate continuous history', async (t) => {
  assert.deepEqual(reference.snapshots.map(({ referenceDate }) => referenceDate), [
    firstDate, '2026-07-29', '2026-09-05', '2026-09-21', '2026-09-25',
    affectedDate, '2026-09-27', '2026-10-04', '2026-10-05', '2026-10-20',
  ])
  assert.equal(reference.history.length, 90)
  const dayMs = 86_400_000
  for (const [index, row] of reference.history.entries()) {
    assert.equal(Date.parse(row.date), Date.parse(firstDate) + index * dayMs)
    for (const id of Object.keys(summaryFields)) {
      assert.equal(row.values[id] === null, Boolean(row.missing?.[id]))
    }
  }
  for (const { referenceDate, dataCutoff, revisionMorning } of reference.snapshots) {
    assert.ok(dataCutoff >= referenceDate)
    assert.equal(Date.parse(revisionMorning) - Date.parse(dataCutoff), dayMs)
    const body = wire(referenceDate)
    const result = await read(t, body, { date: referenceDate })
    assert.equal(result.kind, 'available', referenceDate)
    assert.equal(result.data.trend.metrics[0].series.at(-1).rows.length,
      (Date.parse(referenceDate) - Date.parse(firstDate)) / dayMs + 1)
  }
  assert.equal((await read(t, wire(null))).data.referenceDate, '2026-10-20')
  assert.equal(fixture('2026-09-24'), null)
  assert.match(fullDate(affectedDate), /۴ مهر ۱۴۰۵/)
  assert.equal(shortDate(affectedDate), '۴ مهر')
})

test('day 1 distinguishes an undefined rate, zero deliveries and a valid one-point history', async (t) => {
  const body = wire(firstDate)
  const { operational } = body.sections
  assert.deepEqual(operational.delivery, { status: 'not-computable', value: null })
  assert.equal(missingKpiLabel(operational.delivery.status), 'قابل محاسبه نیست')
  assert.equal(operational.delivered, 0)
  assert.equal(operational.deliveryStatus, null)
  for (const { rows } of metric(body, 'K_ORG_ONTIME').series) {
    assert.deepEqual(rows.map(({ date, current }) => [date, current.status]), [[firstDate, 'not-computable']])
  }

  // The dataset has no zero for these six KPI series. Exercise an explicit zero and an unavailable result at the boundary.
  for (const [id, observation] of [
    ['K_ORG_ORDERS', { status: 'available', value: '0' }],
    ['K_ORG_CSAT', { status: 'unavailable', value: null }],
  ]) {
    const [section, field] = summaryFields[id]
    body.sections[section][field] = observation
    const entry = metric(body, id)
    entry.reference = observation
    for (const series of entry.series) series.rows[0].current = observation
  }
  const result = await read(t, body, { date: firstDate })
  assert.equal(result.kind, 'available')
  assert.equal(amount(result.data.financial.orders.value), '۰')
  assert.deepEqual(result.data.trend.metrics.find(({ id }) => id === 'K_ORG_ORDERS').series[0].rows[0].current,
    { status: 'available', value: '0' })
  assert.equal(missingKpiLabel(result.data.operational.csat.status), 'نتیجه در دسترس نیست')
})

test('day 66 preserves partial history before arrival and uses the latest correction after arrival', async (t) => {
  const before = wire(affectedDate, true)
  assert.deepEqual(before.dates.map(({ referenceDate }) => referenceDate), [
    affectedDate, '2026-09-25', '2026-09-21', '2026-09-05', '2026-07-29', firstDate,
  ])
  assert.equal(fixture('2026-09-27', true), null)
  assert.equal(before.snapshot.snapshotId, 'arka-reference-066-066')
  assert.equal(before.snapshot.dataCutoff, affectedDate)
  assert.equal(before.snapshot.revisionMorning, '2026-09-27')
  assert.equal(before.snapshot.correction, null)
  assert.equal(before.sections.operational.responses, null)
  for (const id of ['K_ORG_CSAT', 'K_ORG_FRT_MED']) {
    const entry = metric(before, id)
    assert.deepEqual(entry.reference, { status: 'missing-source', value: null })
    assert.equal(missingKpiLabel(entry.reference.status), 'داده دریافت نشده')
    for (const { rows, hasPrevious } of entry.series) {
      assert.equal(hasPrevious, false)
      assert.ok(rows.slice(0, -1).every(({ current }) => current.status === 'available'))
      assert.equal(rows.at(-1).date, affectedDate)
      assert.deepEqual(rows.at(-1).current, entry.reference)
    }
  }
  assert.equal((await read(t, before, { date: affectedDate, beforeArrival: true })).kind, 'available')

  const atArrival = wire('2026-09-27')
  assert.equal(metric(atArrival, 'K_ORG_REV_MTD_ATTAIN').series[0].rows.at(-2).current.value, '94.3')
  assert.equal(metric(atArrival, 'K_ORG_CSAT').series[0].rows.at(-2).current.value, '3.84')
  const after = wire(affectedDate)
  assert.equal(after.snapshot.snapshotId, 'arka-reference-066-070')
  assert.equal(after.snapshot.dataCutoff, '2026-09-30')
  assert.equal(after.snapshot.revisionMorning, '2026-10-01')
  assert.equal(after.snapshot.correction.arrivalDate, '2026-09-27')
  assert.deepEqual(after.snapshot.correction.metricIds, ['K_ORG_REV_MTD_ATTAIN', 'K_ORG_CSAT', 'K_ORG_FRT_MED'])
  assert.equal(after.sections.operational.responses, 25)
  assert.equal(after.sections.operational.csat.value, '3.84')
  assert.equal(after.sections.operational.responseTime.value, '16.98')
  assert.equal(after.sections.financial.attainment.value, '93.8')
  assert.equal((await read(t, after, { date: affectedDate })).kind, 'available')
})

test('validator rejects a disagreement in any summary KPI or range endpoint', async (t) => {
  const body = wire(affectedDate)
  for (const [id, [section, field]] of Object.entries(summaryFields)) {
    const wrongSummary = structuredClone(body)
    wrongSummary.sections[section][field].value = '0'
    assert.equal((await read(t, wrongSummary, { date: affectedDate })).kind, 'error', id)
    for (const index of [0, 1, 2, 3]) {
      const wrongTrend = structuredClone(body)
      metric(wrongTrend, id).series[index].rows.at(-1).current.value = '0'
      assert.equal((await read(t, wrongTrend, { date: affectedDate })).kind, 'error', `${id} range ${index}`)
    }
  }
})

test('validator rejects mismatched scope, scenario, revision or dates', async (t) => {
  const mutations = {
    scope: (body) => { body.scopeId = 'U_SUP' },
    scenario: (body) => { body.beforeArrival = true },
    morning: (body) => { body.snapshot.revisionMorning = body.snapshot.dataCutoff },
    snapshotId: (body) => { body.snapshot.snapshotId = 'intermediate-revision' },
    correction: (body) => { body.snapshot.correction.arrivalDate = '2026-10-01' },
    futureObservation: (body) => { metric(body, 'K_ORG_ORDERS').series[0].rows.at(-1).date = '2026-09-27' },
    truncatedRange: (body) => { metric(body, 'K_ORG_ORDERS').series[1].rows.shift() },
    inconsistentHistory: (body) => { metric(body, 'K_ORG_ORDERS').series[0].rows[2].current.value = '0' },
    inconsistentComparison: (body) => { metric(body, 'K_ORG_NET_REV').series[0].rows[2].previous = '0' },
  }
  for (const [name, mutate] of Object.entries(mutations)) {
    const body = wire(affectedDate)
    mutate(body)
    assert.equal((await read(t, body, { date: affectedDate })).kind, 'error', name)
  }
  assert.equal((await read(t, wire(affectedDate), { date: '2026-09-25' })).kind, 'error')
  const before = wire(affectedDate, true)
  metric(before, 'K_ORG_CSAT').reference.status = 'not-computable'
  assert.equal((await read(t, before, { date: affectedDate, beforeArrival: true })).kind, 'error')
})

test('client refuses analytical data for a different authorization context', async (t) => {
  const body = wire(null)
  for (const field of ['policyVersion', 'organizationVersion', 'snapshotId', 'scopeId']) {
    const expectedKey = dashboardAccessKey({ ...session, dashboard: { ...session.dashboard, [field]: 'changed' } })
    assert.equal((await read(t, body, { expectedKey })).kind, 'forbidden', field)
  }
})

test('middleware rechecks the account session and limits units to authorized direct children', async (t) => {
  const plugin = mockDashboardAnalytics('http://localhost:5080')
  let handler
  plugin.configureServer({ middlewares: { use(path, middleware) {
    assert.equal(path, dashboardMockPath)
    handler = middleware
  } } })
  const limitedSession = structuredClone(session)
  limitedSession.dashboard.visibleScopes = [
    { id: 'ORG', parentId: null }, { id: 'U_SUP', parentId: 'ORG' }, { id: 'T_RSP', parentId: 'U_SUP' },
  ]
  const accountRead = t.mock.method(globalThis, 'fetch', async (url, options) => {
    assert.equal(url.pathname, '/api/account/session')
    return options.headers.Cookie === 'test-session=valid' ? Response.json(limitedSession) : new Response(null, { status: 401 })
  })

  async function request(cookie, url) {
    const result = { headers: {} }
    await handler({ method: 'GET', url, headers: { cookie } }, {
      setHeader(name, value) { result.headers[name] = value },
      writeHead(status) { result.status = status; return this },
      end(body) { if (body) result.body = JSON.parse(body) },
    })
    return result
  }

  assert.equal((await request('', '/')).status, 401)
  const allowed = await request('test-session=valid', `/?date=${affectedDate}`)
  assert.equal(allowed.status, 200)
  assert.equal(allowed.headers['Cache-Control'], 'no-store')
  assert.equal(allowed.body.authorizationKey, dashboardAccessKey(limitedSession))
  assert.deepEqual(allowed.body.sections.units.map(({ id }) => id), ['U_SUP'])
  assert.equal((await request('test-session=valid', '/?date=2026-09-31')).status, 400)
  assert.equal(accountRead.mock.callCount(), 3)
})
