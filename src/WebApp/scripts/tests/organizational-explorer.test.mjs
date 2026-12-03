import assert from 'node:assert/strict'
import { test } from 'node:test'
import { mockDashboardAnalytics } from '../../src/features/dashboard/fixtures/mock-dashboard-analytics.ts'
import { effectiveScopeLinks, permitsScope, readScopedDashboardFixture } from '../../src/features/dashboard/fixtures/scoped-dashboard-data.ts'
import { selectReferenceSnapshot } from '../../src/features/dashboard/fixtures/senior-dashboard-data.ts'
import { closeBranch, selectBranch, selectedChild } from '../../src/features/dashboard/organization-branch.ts'
import { currentScopedResult, fetchScopedDashboard } from '../../src/features/dashboard/analytics/scoped-dashboard-api.ts'
import { toScopedKpiCard } from '../../src/features/dashboard/scoped-kpi-card.ts'
import { dashboardAccessKey } from '../../src/shared/session/account-session.ts'

const rootId = 'ORG'
const baselineLinks = [
  { id: rootId, parentId: null },
  { id: 'U_SAL', parentId: rootId },
  { id: 'U_OPS', parentId: rootId },
  { id: 'U_SUP', parentId: rootId },
]
const marketplaceLink = { id: 'T_MKT', parentId: 'U_SAL' }
const actualKpis = {
  U_SAL: { K_SAL_B2C_REV: '576.3', K_SAL_CONV: '2.42', K_SAL_PAYFAIL: '4.39' },
  U_OPS: { K_OPS_ONTIME: '89.0', K_OPS_PICK_MED: '2.96' },
  U_SUP: { K_SUP_FRT_MED: '2.52', K_SUP_CSAT: '4.29', K_SUP_TICKETS: '73', K_SUP_BACKLOG: '52' },
}
const beforeId = selectReferenceSnapshot(null, true).selected.snapshotId

function fixture(scopeId, date, beforeArrival = false) {
  const { referenceDate, dataCutoff, revisionMorning, snapshotId } = selectReferenceSnapshot(date, beforeArrival).selected
  const snapshot = { referenceDate, dataCutoff, revisionMorning, snapshotId }
  return { snapshot, data: readScopedDashboardFixture(scopeId, snapshot, baselineLinks, beforeId) }
}

function account(links) {
  return {
    managerId: 'isolated-account', canManageAccounts: false, antiforgeryToken: 'test-token', pageAccess: 'authorized',
    capabilities: ['dashboard'], dashboard: {
      role: 'seniorManager', managedScopeType: 'organization', scopeId: rootId, visibleScopes: links,
      organizationVersion: 'org-v1', policyVersion: 'policy-v1', snapshotId: 'account-projection',
    },
  }
}

test('nine registered direct unit KPIs retain historical windows, outcomes and continuous ranges', () => {
  const { available } = selectReferenceSnapshot(null, false)
  assert.equal(available.length, 10)
  for (const [scopeId, expected] of Object.entries(actualKpis)) {
    const latest = fixture(scopeId, null).data
    assert.deepEqual(Object.fromEntries(latest.metrics.map(({ id, reference }) => [id, reference.value])), expected)
    assert.deepEqual(latest.groups.flatMap(({ metricIds }) => metricIds), Object.keys(expected))
    for (const { referenceDate } of available) {
      const { data } = fixture(scopeId, referenceDate)
      assert.equal(data.historyStart, '2026-07-23')
      for (const { reference, series } of data.metrics) {
        assert.deepEqual(series.map(({ range }) => range), [7, 14, 30, 0])
        const history = series.at(-1).rows
        assert.equal(history.length, (Date.parse(referenceDate) - Date.parse(data.historyStart)) / 86_400_000 + 1)
        for (const [index, row] of history.entries()) {
          assert.equal(Date.parse(row.date), Date.parse(data.historyStart) + index * 86_400_000)
        }
        for (const { rows } of series) {
          assert.equal(rows.at(-1).date, referenceDate)
          assert.deepEqual(rows.at(-1).current, reference)
        }
      }
    }
  }
  const operations = fixture('U_OPS', '2026-07-23').data.metrics[0]
  assert.deepEqual(operations.reference, { value: null, status: 'not-computable' })
  assert.deepEqual(operations.evaluation, { kind: 'threshold', target: 95, warning: 90, critical: 85, direction: 1, status: null })
  const sales = fixture('U_SAL', null).data.metrics
  assert.equal(sales[0].evaluation.kind, 'weekday-baseline')
  assert.ok(sales[0].evaluation.baseline > 0)
  assert.equal(sales[0].series[2].hasPrevious, false)
  assert.equal(sales[2].evaluation.direction, -1)
  assert.equal(fixture('U_SUP', null).data.metrics.at(-1).window, 'history')
})

test('day 66 separates missing unit sources from the pinned restatement', () => {
  const before = fixture('U_SUP', '2026-09-26', true)
  const after = fixture('U_SUP', '2026-09-26')
  assert.equal(before.snapshot.snapshotId, 'arka-reference-066-066')
  assert.equal(after.snapshot.snapshotId, 'arka-reference-066-070')
  assert.equal(after.snapshot.dataCutoff, '2026-09-30')
  assert.deepEqual(before.data.correctedMetricIds, [])
  for (const metric of before.data.metrics) {
    assert.deepEqual(metric.reference, { status: 'missing-source', value: null })
    assert.equal(metric.series[0].hasPrevious, false)
  }
  assert.deepEqual(after.data.correctedMetricIds, Object.keys(actualKpis.U_SUP))
  assert.ok(after.data.metrics.every(({ reference }) => reference.status === 'available'))
  assert.equal(after.data.metrics[1].reference.value, '3.84')
  assert.equal(fixture('U_OPS', '2026-09-26', true).data.metrics[0].reference.status, 'available')
})

test('Explorer card inputs preserve the supplied unit KPI results and snapshot corrections', () => {
  const variants = {
    U_SAL: ['baseline', 'threshold', 'threshold'],
    U_OPS: ['target', 'threshold'],
    U_SUP: ['threshold', 'threshold', 'baseline', 'threshold'],
  }
  for (const [scopeId, expected] of Object.entries(variants)) {
    const { metrics } = fixture(scopeId, null).data
    assert.deepEqual(metrics.map((metric) => toScopedKpiCard(metric, false).comparison.variant), expected)
  }

  const [revenue, conversion, payment] = fixture('U_SAL', null).data.metrics
  const revenueCard = toScopedKpiCard(revenue, false)
  assert.equal(revenueCard.comparison.baseline.numeric, revenue.evaluation.baseline)
  assert.match(revenueCard.comparison.context, /بیشتر بهتر است/)
  assert.equal(revenueCard.comparison.deviation, undefined)
  assert.equal(toScopedKpiCard(conversion, false).comparison.direction, 'higher')
  assert.deepEqual(toScopedKpiCard(payment, false).comparison, {
    variant: 'threshold', status: 'healthy', direction: 'lower',
    target: { text: '۴', numeric: 4 }, warning: { text: '۷', numeric: 7 }, critical: { text: '۱۰', numeric: 10 },
  })

  const delivery = fixture('U_OPS', null).data.metrics[0]
  const deliveryCard = toScopedKpiCard(delivery, false)
  assert.deepEqual(deliveryCard.value, { kind: 'available', text: '۸۹٫۰', numeric: 89 })
  assert.equal(deliveryCard.unit, 'درصد')
  assert.deepEqual(deliveryCard.comparison, {
    variant: 'target', status: 'warning', target: { text: '۹۵', numeric: 95 }, showProgress: true,
    context: 'بیشتر بهتر است · هشدار ۹۰ · بحرانی ۸۵',
  })
  const firstDay = fixture('U_OPS', '2026-07-23').data.metrics[0]
  assert.deepEqual(toScopedKpiCard(firstDay, false).value, { kind: 'not-computable' })
  assert.equal(toScopedKpiCard(firstDay, false).comparison.status, 'unavailable')

  const before = fixture('U_SUP', '2026-09-26', true).data
  const after = fixture('U_SUP', '2026-09-26').data
  const beforeCard = toScopedKpiCard(before.metrics[1], before.correctedMetricIds.includes('K_SUP_CSAT'))
  const afterCard = toScopedKpiCard(after.metrics[1], after.correctedMetricIds.includes('K_SUP_CSAT'))
  assert.deepEqual(beforeCard.value, { kind: 'missing' })
  assert.equal(beforeCard.corrected, false)
  assert.deepEqual(afterCard.value, { kind: 'available', text: '۳٫۸۴', numeric: 3.84 })
  assert.equal(afterCard.corrected, true)
  assert.match(toScopedKpiCard(after.metrics[2], true).comparison.context, /کمتر بهتر است/)

  const unavailable = {
    ...revenue, reference: { status: 'unavailable', value: null },
    evaluation: { ...revenue.evaluation, baseline: null, status: null },
  }
  assert.deepEqual(toScopedKpiCard(unavailable, false).value, { kind: 'unavailable' })
  assert.equal(toScopedKpiCard(unavailable, false).comparison.baseline, undefined)
  assert.equal(toScopedKpiCard(unavailable, false).comparison.status, 'unavailable')

  for (const [value, localized, numeric] of [['0.00', '۰٫۰۰', 0], ['-15.40', '-۱۵٫۴۰', -15.4]]) {
    const available = { ...revenue, reference: { status: 'available', value } }
    const card = toScopedKpiCard(available, false)
    assert.deepEqual(card.value, { kind: 'available', text: localized, numeric })
    assert.equal(card.comparison.status, revenueCard.comparison.status)
  }
})

test('scope reads require a live session, pin data to the root snapshot, and withhold ungranted teams', async (t) => {
  let visibleScopes = baselineLinks
  let verifiedReads = 0
  const accountRead = t.mock.method(globalThis, 'fetch', async (url, options) => {
    assert.equal(url.pathname, '/api/account/session')
    verifiedReads++
    return options.headers.Cookie === 'test-session=valid'
      ? Response.json(account(visibleScopes)) : new Response(null, { status: 401 })
  })
  let handler
  mockDashboardAnalytics('http://localhost:5080').configureServer({ middlewares: { use(_path, middleware) { handler = middleware } } })

  async function get(scopeId, date, snapshot, cookie = 'test-session=valid') {
    const result = {}
    const url = '/?' + new URLSearchParams({ scope: scopeId, date, snapshot })
    await handler({ method: 'GET', url, headers: { cookie } }, {
      setHeader() {},
      writeHead(status) { result.status = status; return this },
      end(body) { if (body) result.body = JSON.parse(body) },
    })
    return result
  }

  const day74 = ['2026-10-04', 'arka-reference-074-074']
  const day75 = ['2026-10-05', 'arka-reference-075-075']
  assert.equal((await get('U_SAL', ...day75, '')).status, 401)
  assert.equal((await get('T_MKT', ...day75)).status, 403)
  assert.equal((await get('U_SAL', day75[0], day74[1])).status, 409)
  let sale = await get('U_SAL', ...day75)
  assert.equal(sale.status, 200)
  assert.deepEqual(sale.body.data.children, [])
  assert.deepEqual(sale.body.data.metrics.map(({ id }) => id), Object.keys(actualKpis.U_SAL))
  assert.equal(sale.body.authorizationKey, dashboardAccessKey(account(visibleScopes)))

  visibleScopes = [...baselineLinks, marketplaceLink]
  // Senior scope stays at the direct Unit level even if a nested link reaches the mock.
  sale = await get('U_SAL', ...day74)
  assert.deepEqual(sale.body.data.children, [])
  assert.equal((await get('T_MKT', ...day74)).status, 403)
  sale = await get('U_SAL', ...day75)
  assert.deepEqual(sale.body.data.children, [])
  const team = await get('T_MKT', ...day75)
  assert.equal(team.status, 403)

  visibleScopes = baselineLinks
  assert.equal((await get('T_MKT', ...day75)).status, 403)
  assert.equal(verifiedReads, 9)
  assert.equal(accountRead.mock.callCount(), verifiedReads)
})

test('branch selection uses authorized edges at every depth and removes replaced or inactive descendants', () => {
  const extraLinks = [
    { id: 'team', parentId: 'U_SAL' }, { id: 'group', parentId: 'team' }, { id: 'desk', parentId: 'group' },
    { id: 'unlinked', parentId: 'unlinked' }, { id: 'hidden', parentId: 'missing' },
  ]
  const links = [...baselineLinks, ...extraLinks]
  assert.equal(permitsScope(links, rootId, 'desk'), true)
  assert.equal(permitsScope(links, rootId, 'unlinked'), false)
  assert.equal(permitsScope(links, rootId, 'hidden'), false)
  assert.equal(permitsScope([...links, links[0]], rootId, 'desk'), false)
  assert.equal(permitsScope(links, 'U_OPS', 'desk'), false)
  const deepHistory = effectiveScopeLinks(links, rootId, '2026-10-04', links)
  assert.equal(permitsScope(deepHistory, rootId, 'desk'), true)
  const historicalMove = effectiveScopeLinks(links, rootId, '2026-10-04', [
    ...baselineLinks, ...extraLinks.map((link) => link.id === 'team' ? { ...link, parentId: 'U_OPS' } : link),
  ])
  assert.equal(historicalMove.find(({ id }) => id === 'team').parentId, 'U_OPS')
  assert.equal(permitsScope(historicalMove, rootId, 'desk'), true)
  const branch = ['U_SAL', 'team', 'group', 'desk'].reduce((path, id, depth) => selectBranch(path, depth, id), [])
  assert.equal(branch.length, 4)
  assert.equal(selectedChild(branch, 3, [{ id: 'desk', name: 'Desk' }]).id, 'desk')
  assert.equal(selectBranch(branch, 3, 'U_SAL'), branch)
  assert.deepEqual(selectBranch(branch, 1, 'sibling team'), ['U_SAL', 'sibling team'])
  assert.deepEqual(selectBranch(branch, 0, 'U_OPS'), ['U_OPS'])
  assert.deepEqual(closeBranch(branch, 2, 'group'), ['U_SAL', 'team'])
  assert.deepEqual(closeBranch(branch, 0, 'U_SAL'), [])
  assert.equal(closeBranch(branch, 0, 'old sibling'), branch)

  const marketplacePath = ['U_SAL', 'T_MKT']
  const day74 = effectiveScopeLinks([...links, marketplaceLink], rootId, '2026-10-04')
  assert.equal(permitsScope(day74, rootId, 'T_MKT'), false)
  const historicalChildren = day74.filter(({ parentId }) => parentId === 'U_SAL')
  assert.equal(selectedChild(marketplacePath, 1, historicalChildren), undefined)
  assert.deepEqual(closeBranch(marketplacePath, 1, 'T_MKT'), ['U_SAL'])
})

test('scoped response validation refuses stale context, malformed series and canceled reads', async (t) => {
  const authorizationKey = dashboardAccessKey(account(baselineLinks))
  const { snapshot, data } = fixture('U_SUP', null)
  const request = { authorizationKey, scopeId: 'U_SUP', snapshot, beforeArrival: false }
  const wire = { source: 'development-mock', ...request, data }
  const response = t.mock.method(globalThis, 'fetch', async () => Response.json(wire))
  const controller = new AbortController()
  assert.equal((await fetchScopedDashboard(controller.signal, request)).kind, 'available')
  assert.equal((await fetchScopedDashboard(controller.signal, { ...request, scopeId: 'U_SAL' })).kind, 'error')
  assert.equal((await fetchScopedDashboard(controller.signal, { ...request, authorizationKey: 'revoked' })).kind, 'forbidden')
  assert.equal((await fetchScopedDashboard(controller.signal, { ...request, beforeArrival: true })).kind, 'error')
  assert.equal((await fetchScopedDashboard(controller.signal, { ...request, snapshot: fixture('U_SUP', '2026-10-05').snapshot })).kind, 'error')

  const altered = structuredClone(wire)
  altered.data.metrics[0].series[0].rows.at(-1).current.value = '999'
  response.mock.mockImplementation(async () => Response.json(altered))
  assert.equal((await fetchScopedDashboard(controller.signal, request)).kind, 'error')

  const validZero = structuredClone(wire)
  const metric = validZero.data.metrics.find(({ id }) => id === 'K_SUP_BACKLOG')
  metric.reference.value = '0'
  for (const series of metric.series) series.rows.at(-1).current.value = '0'
  response.mock.mockImplementation(async () => Response.json(validZero))
  const result = await fetchScopedDashboard(controller.signal, request)
  assert.equal(result.kind, 'available')
  assert.equal(result.data.metrics.at(-1).reference.value, '0')
  const read = { request, attempt: 0, result }
  assert.equal(currentScopedResult(request, 0, read), result)
  assert.equal(currentScopedResult({ ...request }, 0, read), undefined)
  assert.equal(currentScopedResult(request, 1, read), undefined)
  assert.equal(currentScopedResult(undefined, 0, read), undefined)

  let release
  response.mock.mockImplementation(() => new Promise((resolve) => { release = resolve }))
  const pending = fetchScopedDashboard(controller.signal, request)
  controller.abort()
  release(Response.json(wire))
  await assert.rejects(pending, { name: 'AbortError' })
})
