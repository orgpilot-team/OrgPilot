import test from 'node:test'
import assert from 'node:assert/strict'
import { reportDates } from '../../src/features/reports/report-dates.ts'
import { persianMonth, shiftPersianMonth } from '../../src/shared/design-system/patterns/persian-calendar.ts'
import { readPublishedReport, readReportDirectory } from '../../src/shared/api/published-report-api.ts'

const access = { managerId: 'M1', dashboard: {
  snapshotId: 'current', scopeId: 'ORG', organizationVersion: 'org-1', policyVersion: 'policy-1',
} }
const version = (id, reportDay, dataThrough, revised = false) => ({
  versionRef: `report-version/${id}`, reportId: id, reportDay, dataThrough, scopeId: 'ORG',
  snapshotId: `snapshot-${id}`, organizationVersion: 'org-1', policyVersion: 'policy-1',
  versionKind: revised ? 'restated' : 'as_reported', predecessorRef: revised ? 'report-version/original' : null,
  originalRef: revised ? 'report-version/original' : null, restatementReason: revised ? 'اصلاح داده' : null,
  publishedAt: revised ? '2026-04-01T07:30:00Z' : '2026-03-21T07:30:00Z',
})
const revised = version('revised', 81, '2026-03-31', true)
const original = version('original', 81, '2026-03-31')
const older = version('older', 71, '2026-03-20')
const page = (items, nextBeforeVersionRef = null) => ({ snapshotId: 'current', scopeId: 'ORG', items, nextBeforeVersionRef })

test('the report date is the morning after cutoff, with the latest version first and gaps preserved', () => {
  assert.deepEqual([...reportDates([revised, original, older])], [
    ['2026-04-01', [revised, original]], ['2026-03-21', [older]],
  ])
  assert.equal(reportDates([]).size, 0)
})

test('the Persian report calendar shows all days, starts on Saturday, and crosses Nowruz', () => {
  const mehr = persianMonth('2026-10-21')
  assert.equal(mehr.title, 'مهر ۱۴۰۵')
  assert.equal(mehr.cells[0], null)
  assert.equal(mehr.cells[4], '2026-09-23')
  assert.equal(mehr.cells[32], '2026-10-21')
  assert.equal(mehr.cells.filter(Boolean).length, 30)
  assert.equal(mehr.cells.length % 7, 0)
  assert.equal(persianMonth(shiftPersianMonth('2026-10-21', -1)).title, 'شهریور ۱۴۰۵')
  assert.equal(persianMonth(shiftPersianMonth('2027-03-01', 1)).title, 'فروردین ۱۴۰۶')
  assert.equal(persianMonth(shiftPersianMonth('2027-03-21', -1)).title, 'اسفند ۱۴۰۵')
  assert.equal(persianMonth('2025-03-18').cells.filter(Boolean).length, 30)
})

test('reads all authorized metadata pages using one current projection and the server cursor', async t => {
  const requests = []
  t.mock.method(globalThis, 'fetch', async (path, options) => {
    const url = new URL(path, 'https://test.invalid')
    assert.equal(url.pathname, '/api/account/reports')
    assert.equal(url.searchParams.get('expectedSnapshotId'), 'current')
    assert.equal(url.searchParams.has('limit'), false)
    assert.equal(options.cache, 'no-store')
    requests.push(url.searchParams.get('beforeVersionRef'))
    return Response.json(requests.length === 1 ? page([revised], revised.versionRef) : page([original, older]))
  })
  assert.deepEqual(await readReportDirectory(access, new AbortController().signal), [revised, original, older])
  assert.deepEqual(requests, [null, revised.versionRef])
})

test('rejects changed scope and repeated cursors and preserves permission errors', async t => {
  let response = () => Response.json({ ...page([revised]), scopeId: 'another' })
  const fetch = t.mock.method(globalThis, 'fetch', async () => response())
  const read = () => readReportDirectory(access, new AbortController().signal)
  await assert.rejects(read())
  response = () => Response.json(page([revised], revised.versionRef))
  await assert.rejects(read())
  assert.equal(fetch.mock.callCount(), 3)
  for (const status of [401, 403, 409]) {
    response = () => new Response(null, { status })
    await assert.rejects(read(), { status })
  }
})

test('reads the immutable historical version and keeps exact evidence even when a chart is rejected', async t => {
  const row = { kpi_id: 'KPI', entity_id: 'ORG', dim: '', kpi_date: '2026-03-31', value: 'EXACT', query_id: 'query-1' }
  const response = {
    version: original, presentation: { schemaVersion: '1.0', contentType: 'report', contentId: original.reportId,
      contentVersion: original.versionRef, scopeRef: 'ORG', snapshotId: original.snapshotId, status: 'available',
      content: { report_day: 81, manager_id: 'M1', items: [], numbers: [row], data_issues: [], text_fa: 'خلاصهٔ گزارش' },
      charts: [{ chartId: 'invalid-chart' }], unavailableCharts: [] },
  }
  t.mock.method(globalThis, 'fetch', async path => {
    const url = new URL(path, 'https://test.invalid')
    assert.equal(url.pathname, '/api/account/reports/version')
    assert.equal(url.searchParams.get('expectedSnapshotId'), 'current')
    assert.equal(url.searchParams.get('versionRef'), original.versionRef)
    return new Response(JSON.stringify(response).replace('"EXACT"', '9007199254740993.125'))
  })
  const read = () => readPublishedReport(access, original, new AbortController().signal)
  const { view, exactValues } = await read()
  assert.equal(view.presentation.content.text_fa, 'خلاصهٔ گزارش')
  assert.equal(exactValues.get(view.presentation.content.numbers[0]), '9007199254740993.125')
  assert.deepEqual(view.presentation.charts, [])
  assert.equal(view.presentation.unavailableCharts[0].chartId, 'invalid-chart')
  response.presentation.snapshotId = 'current'
  await assert.rejects(read())
})

test('keeps numeric wire values in engines without JSON reviver source metadata', async t => {
  const nativeParse = JSON.parse
  t.mock.method(JSON, 'parse', (json, reviver) => nativeParse(json, typeof reviver === 'function'
    ? function (key, value) { return reviver.call(this, key, value) } : undefined))
  const { readPublishedReport: readLegacy } = await import('../../src/shared/api/published-report-api.ts?legacy-json')
  const number = { kpi_id: 'KPI', entity_id: 'ORG', dim: '', kpi_date: '2026-03-31', value: 'NUMBER' }
  const item = { ...number, item_id: 'finding', status: 'ongoing', causes: [], owner_manager_id: 'M1',
    value: 'FINDING', evidence: [{ ...number, value: 'EVIDENCE' }] }
  const content = { report_day: 81, manager_id: 'M1', items: [item], numbers: [number], data_issues: [],
    text_fa: 'در متن "value":900 ثبت شده است.' }
  const response = { version: original, presentation: { schemaVersion: '1.0', contentType: 'report',
    contentId: original.reportId, contentVersion: original.versionRef, scopeRef: 'ORG', snapshotId: original.snapshotId,
    status: 'available', content, charts: [], unavailableCharts: [] } }
  t.mock.method(globalThis, 'fetch', async () => new Response(JSON.stringify(response)
    .replace('"value":"NUMBER"', '"val\\u0075e":9007199254740993.125')
    .replace('"FINDING"', '-0.0004').replace('"EVIDENCE"', '1.275e+5')))
  const { view, exactValues } = await readLegacy(access, original, new AbortController().signal)
  const { numbers, items, text_fa } = view.presentation.content
  assert.equal(text_fa, content.text_fa)
  assert.equal(exactValues.get(numbers[0]), '9007199254740993.125')
  assert.equal(exactValues.get(items[0]), '-0.0004')
  assert.equal(exactValues.get(items[0].evidence[0]), '1.275e+5')
})

 
test('report indicator grouping requires matching scope, query, date and dimension', async () => {
  const { reportIndicatorGroups } = await import('../../src/features/reports/report-indicators.ts')
  const scalar = { kpi_id: 'KPI', entity_id: 'ORG', dim: '', kpi_date: '2026-03-31', value: 4, query_id: 'q' }
  const otherScope = { ...scalar, entity_id: 'UNIT' }
  const otherQuery = { ...scalar, query_id: 'different' }
  const otherDate = { ...scalar, kpi_date: '2026-03-30' }
  const dimension = { ...scalar, dim: 'app' }
  const lineage = { queryId: 'q', measureRef: 'KPI', scopeRef: 'ORG', snapshotId: 'snap', sourceVersion: 'v' }
  const chart = { type: 'line', measureRef: 'KPI', scopeRef: 'ORG', snapshotId: 'snap', sourceVersion: 'v',
    categories: [{ id: scalar.kpi_date }], series: [{ points: [{ categoryId: scalar.kpi_date, lineage }] }] }
  const bars = { ...chart, type: 'bar', categories: [{ id: 'app' }],
    series: [{ points: [{ categoryId: 'app', lineage }] }] }
  const chartOnly = { ...chart, measureRef: 'OTHER' }
  const groups = reportIndicatorGroups([scalar, otherScope, otherQuery, otherDate, dimension],
    [chart, bars, chartOnly], scalar.kpi_date)
  assert.deepEqual(groups.map(group => group.metrics), [[scalar], [dimension], [], [otherScope], [otherQuery, otherDate]])
  assert.equal(groups[2].chart, chartOnly)
  assert.equal(groups[3].chart, undefined)
})
