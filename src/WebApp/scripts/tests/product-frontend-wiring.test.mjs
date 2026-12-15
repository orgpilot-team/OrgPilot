import test from 'node:test'
import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { productRequest, productUrl, ProductHttpError } from '../../src/shared/api/product-http.ts'
import { validateOperationResponse } from '../../src/shared/api/contract-validation.ts'
import { pollJob } from '../../src/features/assistant/assistant-backend-api.ts'
import { questionContext } from '../../src/features/assistant/question-context.ts'
import { documentAccept, documentAttachmentIssue } from '../../src/features/assistant/document-attachment.ts'
import { createPresentationReadCache, PresentationReadScope } from '../../src/shared/session/presentation-read-cache.ts'
import { fetchBackendDashboardTrendChart } from '../../src/features/dashboard/analytics/dashboard-backend-api.ts'

const measure = 'K_ORG_NET_REV'
const scopeId = 'ORG'
const snapshot = { id: 'restated-7', organizationVersion: 'org-historical', policyVersion: 'policy-1' }
const dates = Array.from({ length: 7 }, (_, index) => `2026-01-0${index + 1}`)
const from = dates[0], through = dates.at(-1), queryId = '033e9eb0-d6dd-4ace-8e45-29ee7c6baaa7'
const points = dates.map((period, index) => ({ id: `point-${index}`, scopeId, measure, period,
  dimensionType: null, dimensionValue: null, value: `900719925474${index}.125`,
  sourceQueryId: 'published-query', definitionId: 'revenue-v1', unit: 'IRR', precision: 2, label: 'فروش خالص' }))
const sourceVersion = 'a'.repeat(64)
const chart = { schemaVersion: '1.0', policyVersion: `chart-policy-v1/${'b'.repeat(64)}`, chartId: 'history-chart',
  sourceKind: 'dashboard', sourceId: `history/${measure}`, sourceVersion, scopeRef: scopeId, snapshotId: snapshot.id,
  type: 'line', measureRef: measure, titleFa: 'فروش خالص', unit: 'IRR', axis: { unit: 'IRR', displayPrecision: 2 },
  categories: dates.map((id, order) => ({ id, labelFa: id, order })),
  series: [{ id: measure, labelFa: 'فروش خالص', order: 0, unit: 'IRR', points: points.map(point => ({
    categoryId: point.period, value: point.value, lineage: { queryId: point.sourceQueryId, evidenceRef: point.id,
      scopeRef: scopeId, snapshotId: snapshot.id, sourceVersion, measureRef: measure },
  })) }], targetLine: null }
const history = { snapshot, scopeId, cutoff: through, from, through, queryId, outcome: 'available', truncated: false,
  points: [...points].reverse(), nextBeforePeriod: null, nextAfterDimensionValue: null, chart }
const trendRequest = { snapshot, scopeId, cutoff: through, currentSnapshotId: 'current', measure, unit: 'IRR',
  definitionId: 'revenue-v1', sourceQueryId: 'published-query',
  rows: points.map(point => ({ date: point.period, current: { status: 'available', value: point.value },
    previous: null, previousDate: null, evidence: { pointId: point.id, readQueryId: 'scope-receipt' } })) }

test('dashboard trend handoffs open the global Assistant without replacing the host route', async () => {
  const webRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..')
  const [scoped, senior] = await Promise.all([
    readFile(path.join(webRoot, 'src/features/dashboard/components/ScopedTrendAnalysis.tsx'), 'utf8'),
    readFile(path.join(webRoot, 'src/features/dashboard/senior/TrendAnalysis.tsx'), 'utf8'),
  ])
  assert.match(scoped, /useAssistantPanel/)
  assert.match(scoped, /openAssistant\(new URLSearchParams/)
  assert.match(scoped, /scope:metric\.evidence!\.scopeId,snapshot:metric\.evidence!\.snapshotId/)
  assert.doesNotMatch(scoped, /<Link[^>]+\/assistant/)
  assert.match(senior, /useAssistantPanel/)
  assert.match(senior, /openAssistant\(params\)/)
  assert.match(senior, /if\s*\(metric\.evidence\?\.scopeId\)\s*params\.set\('scope',\s*metric\.evidence\.scopeId\)/)
  assert.doesNotMatch(senior, /navigate\(['"]\/assistant/)
})

test('Senior Area keeps exact values and uses one history receipt with the historical and current snapshot fences', async t => {
  const fetch = t.mock.method(globalThis, 'fetch', async (path, request) => {
    const url = new URL(path, 'https://test.invalid')
    assert.equal(url.pathname, '/api/account/dashboard/history')
    assert.deepEqual(Object.fromEntries(url.searchParams), { expectedSnapshotId: 'current', dataThrough: through,
      expectedHistoricalSnapshotId: snapshot.id, scopeId, measure, from, through, limit: '7', includeChart: 'true' })
    assert.equal(request.cache, 'no-store')
    return Response.json(history)
  })
  const result = await fetchBackendDashboardTrendChart(new AbortController().signal, trendRequest)
  assert.equal(fetch.mock.callCount(), 1)
  assert.equal(result.kind, 'available')
  assert.equal(result.queryId, queryId)
  assert.deepEqual(result.chart, chart)
  assert.equal(result.rows[0].current.value, points[0].value)
  assert.deepEqual(result.rows[0].evidence, { pointId: points[0].id, readQueryId: queryId })
})

test('the shared trend request accepts an ordered daily Column with the same evidence rules', async t => {
  const measure = 'K_ORG_ORDERS'
  const daily = points.map(point => ({ ...point, measure }))
  const column = { ...chart, type: 'bar', sourceId: `history/${measure}`, measureRef: measure,
    series: [{ ...chart.series[0], id: measure, points: chart.series[0].points.map(point => ({
      ...point, lineage: { ...point.lineage, measureRef: measure },
    })) }] }
  t.mock.method(globalThis, 'fetch', async path => {
    const params = new URL(path, 'https://test.invalid').searchParams
    assert.equal(params.get('measure'), measure)
    assert.equal(params.get('limit'), '7')
    return Response.json({ ...history, points: [...daily].reverse(), chart: column })
  })
  const result = await fetchBackendDashboardTrendChart(new AbortController().signal, { ...trendRequest, measure })
  assert.equal(result.kind, 'available')
  assert.deepEqual(result.chart, column)
})

test('grouped history binds each previous point to its own business date, receipt, and evidence', async t => {
  const oldDates = dates.map((_, index) => `2025-12-${25 + index}`)
  const priorId = '033e9eb0-d6dd-4ace-8e45-29ee7c6baaa8'
  const prior = points.map((point, index) => ({ ...point, period: oldDates[index], id: `prior-${index}`, value: `-${index}` }))
  const grouped = { ...chart, type: 'grouped_bar', series: [
    { ...chart.series[0], id: 'current' },
    { ...chart.series[0], id: 'previous', order: 1, points: prior.map((source, index) => ({
      ...chart.series[0].points[index], value: source.value,
      lineage: { ...chart.series[0].points[index].lineage, evidenceRef: source.id },
    })) },
  ] }
  const comparison = { current: { from, through, queryId }, previous: {
    from: oldDates[0], through: oldDates.at(-1), queryId: priorId, points: [...prior].reverse(),
  } }
  const reference = { kind: 'target', date: through, value: '123.45', unit: points[0].unit,
    definitionId: points[0].definitionId, sourceQueryId: points[0].sourceQueryId,
    snapshotId: snapshot.id, evidenceRef: points.at(-1).id }
  const presentation = { comparison: true, interpolation: 'linear', fill: 'none',
    references: [reference, { ...reference, kind: 'baseline', evidenceRef: 'wrong' }] }
  let response = { ...history, chart: grouped, chartComparisonEvidence: comparison, chartPresentation: presentation }
  t.mock.method(globalThis, 'fetch', async path => {
    assert.equal(new URL(path, 'https://test.invalid').searchParams.get('chartComparison'), 'true')
    return Response.json(response)
  })
  const request = { ...trendRequest, compare: true, rows: trendRequest.rows.map((row, index) => ({ ...row,
    previous: prior[index].value, previousDate: prior[index].period,
    previousEvidence: { pointId: prior[index].id, readQueryId: 'scope-prior' },
  })) }
  const load = () => fetchBackendDashboardTrendChart(new AbortController().signal, request)
  const result = await load()
  assert.equal(result.kind, 'available')
  assert.equal(result.rows[0].previousDate, oldDates[0])
  assert.deepEqual(result.rows[0].previousEvidence, { pointId: prior[0].id, readQueryId: priorId })
  assert.deepEqual(result.presentation.references, [reference])
  response = { ...response, chartPresentation: { ...presentation, references: [reference,
    { ...reference, value: '125' },
    { ...reference, kind: 'warning', date: dates[0], evidenceRef: points[0].id },
    { ...reference, kind: 'critical', value: '75.250' },
  ] } }
  assert.deepEqual((await load()).presentation.references.map(({ kind, value }) => [kind, value]), [['critical', '75.250']])
  response = { ...response, chartComparisonEvidence: { ...comparison, previous: { ...comparison.previous, queryId } } }
  assert.equal((await load()).kind, 'unavailable')
})

test('Senior Area suppresses incomplete, stale, and mismatched chart evidence', async t => {
  let response = { ...history, points: history.points.slice(0, -1), chart: undefined, chartUnavailableCode: 'data_unavailable' }
  t.mock.method(globalThis, 'fetch', async () => Response.json(response))
  const load = () => fetchBackendDashboardTrendChart(new AbortController().signal, trendRequest)
  assert.deepEqual(await load(), { kind: 'unavailable' })
  response = { ...history, snapshot: { ...snapshot, organizationVersion: 'org-other' } }
  assert.deepEqual(await load(), { kind: 'conflict' })
  const badChart = structuredClone(chart)
  badChart.series[0].points[0].lineage.evidenceRef = points[1].id
  response = { ...history, chart: badChart }
  assert.equal((await load()).evidence.queryId, queryId)
  response = { ...history, points: history.points.map(point => ({ ...point, definitionId: 'other-definition' })) }
  assert.deepEqual(await load(), { kind: 'conflict' })
})

test('Senior Area keeps valid evidence when chart shape or plot precision fails', async t => {
  const badChart = structuredClone(chart)
  badChart.series[0].points[0].value = 1
  let response = { ...history, chart: badChart }
  t.mock.method(globalThis, 'fetch', async () => Response.json(response))
  const load = (request = trendRequest) => fetchBackendDashboardTrendChart(new AbortController().signal, request)
  const rejected = await load()
  assert.equal(rejected.kind, 'unavailable')
  assert.equal(rejected.evidence.queryId, queryId)

  const lossy = '9007199254740993'
  const lossyChart = structuredClone(chart)
  lossyChart.series[0].points[0].value = lossy
  response = { ...history, chart: lossyChart, points: history.points.map(point => point.id === points[0].id ? { ...point, value: lossy } : point) }
  const request = { ...trendRequest, rows: trendRequest.rows.map(row => row.date === from
    ? { ...row, current: { status: 'available', value: lossy } } : row) }
  const unplottable = await load(request)
  assert.equal(unplottable.kind, 'unavailable')
  assert.equal(unplottable.evidence.rows[0].current.value, lossy)
})

test('Senior Area propagates access loss and rejects a successful response after cancellation', async t => {
  const request = new AbortController()
  let status = 401
  t.mock.method(globalThis, 'fetch', async (_, init) => {
    if (status !== 200) return new Response(null, { status })
    request.abort()
    assert.equal(init.signal.aborted, true)
    return Response.json(history)
  })
  assert.deepEqual(await fetchBackendDashboardTrendChart(request.signal, trendRequest), { kind: 'unauthenticated' })
  status = 403
  assert.deepEqual(await fetchBackendDashboardTrendChart(request.signal, trendRequest), { kind: 'forbidden' })
  status = 200
  await assert.rejects(fetchBackendDashboardTrendChart(request.signal, trendRequest), { name: 'AbortError' })
})

test('a presentation cache isolates requests, features, and session lifetimes', () => {
  const dashboard = createPresentationReadCache()
  const workflow = createPresentationReadCache()
  const scope = new PresentationReadScope()
  const original = scope.cacheRevision

  dashboard.set(scope, original, 'latest', 'dashboard result')
  workflow.set(scope, original, 'latest', 'workflow result')
  workflow.set(scope, original, 'older-revision', 'historical workflow result')

  assert.equal(dashboard.get(scope, 'latest'), 'dashboard result')
  assert.equal(workflow.get(scope, 'latest'), 'workflow result')
  assert.equal(workflow.get(scope, 'older-revision'), 'historical workflow result')
  assert.equal(workflow.get(scope, 'different-revision'), undefined)
  assert.equal(dashboard.get(new PresentationReadScope(), 'latest'), undefined)

  scope.clear()
  dashboard.set(scope, original, 'latest', 'late response')
  assert.equal(dashboard.get(scope, 'latest'), undefined)
  assert.equal(workflow.get(scope, 'latest'), undefined)
  dashboard.set(scope, scope.cacheRevision, 'latest', 'fresh result')
  dashboard.set(scope, scope.cacheRevision, 'latest', undefined)
  assert.equal(dashboard.get(scope, 'latest'), undefined)

  const activeRead = scope.revision
  const beforeBlur = scope.cacheRevision
  scope.discardCachedReads()
  dashboard.set(scope, beforeBlur, 'latest', 'response from before blur')
  assert.equal(scope.revision, activeRead)
  assert.equal(dashboard.get(scope, 'latest'), undefined)
})

test('product request pins transport to same origin and validates the operation', async t => {
  const signal = new AbortController().signal
  const path = productUrl('configuration/access')
  assert.equal(productUrl('dashboard/scope', { scopeId: 'U/S', after: undefined }), '/api/account/dashboard/scope?scopeId=U%2FS')
  const fetch = t.mock.method(globalThis, 'fetch', async (url, init) => {
    assert.equal(url, path)
    assert.equal(init.credentials, 'same-origin')
    assert.equal(init.cache, 'no-store')
    assert.equal(init.redirect, 'manual')
    assert.equal(init.method, 'GET')
    return new Response(null, {status:204})
  })
  await assert.rejects(productRequest('unknown',path,signal), /Invalid product response/)
  await assert.rejects(productRequest('unknown','https://other.invalid/api/account/session',signal), /Invalid product path/)
  await assert.rejects(productRequest('unknown',path,signal,{body:{}}), /Missing anti-forgery/)
  assert.equal(fetch.mock.callCount(),1)
})
test('unavailable product data does not invoke a mock or silently become successful', async t => {
  t.mock.method(globalThis,'fetch',async()=>new Response(null,{status:403}))
  await assert.rejects(productRequest('GetDashboardScope','/api/account/dashboard/scope?scopeId=ORG',
    new AbortController().signal), error => error instanceof ProductHttpError && error.status===403)
})
test('new scoped endpoints reject missing envelope fields and expose authorization errors', () => {
  for (const operation of ['GetDashboardCatalog','GetDashboardScope','GetDashboardWorkload','GetManagerQuestionHistory']) {
    assert.equal(validateOperationResponse(operation,200,{}),false)
    assert.equal(validateOperationResponse(operation,403,undefined),true)
  }
})

test('terminal jobs stop polling without a second HTTP call', async () => {
  const seen = []
  let calls = 0
  const outcome = await pollJob(async () => { calls++; return { state: 'succeeded' } },
    value => seen.push(value.state), new AbortController().signal)
  assert.equal(outcome, 'settled')
  assert.equal(calls, 1)
  assert.deepEqual(seen, ['succeeded'])
})

test('a polling deadline aborts an in-flight read without cancelling the durable job', async () => {
  const deadline = new AbortController()
  let updates = 0
  const outcome = await pollJob(signal => {
    assert.equal(signal.aborted, false)
    return new Promise((resolve, reject) => {
      signal.addEventListener('abort', () => reject(signal.reason), { once: true })
      deadline.abort()
    })
  }, () => { updates++ }, new AbortController().signal, deadline.signal)
  assert.equal(outcome, 'expired')
  assert.equal(updates, 0)
})

test('navigation cancellation never publishes a late result', async () => {
  const navigation = new AbortController()
  let updates = 0
  await assert.rejects(pollJob(async () => {
    navigation.abort()
    return { state: 'succeeded' }
  }, () => { updates++ }, navigation.signal), { name: 'AbortError' })
  assert.equal(updates, 0)
})


test('conversation routing keeps authorized historical scope and immutable snapshot', () => {
  const dashboard = {scopeId:'ORG',snapshotId:'current',visibleScopes:[{id:'ORG'},{id:'U1'}]}
  const request = {conversation:null,scope:'U1',snapshot:'historical'}
  assert.deepEqual(questionContext(dashboard,undefined,request),{scopeId:'U1',snapshotId:'historical'})
  assert.equal(questionContext(dashboard,undefined,{...request,scope:'other'}),null)
  assert.equal(questionContext(dashboard,undefined,{...request,conversation:'unknown'}),null)
  const entry = {conversationId:'saved',scopeId:'U1',snapshotId:'historical'}
  assert.deepEqual(questionContext(dashboard,entry,{conversation:'saved',scope:null,snapshot:null}),{scopeId:'U1',snapshotId:'historical'})
  assert.equal(questionContext(dashboard,entry,{conversation:'saved',scope:'ORG',snapshot:null}),null)
  assert.equal(questionContext(dashboard,entry,{conversation:'saved',scope:null,snapshot:'current'}),null)
  assert.deepEqual(questionContext(dashboard,undefined,{conversation:null,scope:null,snapshot:null}),{scopeId:'ORG',snapshotId:'current'})
})


test('document selection follows the approved Markdown and CSV parser contract', () => {
  assert.equal(documentAccept,'.md,.markdown,.csv')
  for (const name of ['note.md','note.MARKDOWN','table.CSV']) {
    assert.equal(documentAttachmentIssue([{name,size:1}]),null)
  }
  for (const name of ['note.txt','note.pdf','note.docx','note.md.exe','note']) {
    assert.notEqual(documentAttachmentIssue([{name,size:1}]),null)
  }
  assert.notEqual(documentAttachmentIssue([{name:'note.md',size:0}]),null)
  assert.notEqual(documentAttachmentIssue([]),null)
  assert.notEqual(documentAttachmentIssue([{name:'a.md',size:1},{name:'b.csv',size:1}]),null)
})

test('report handoff carries the exact immutable edition and optional bounded selection', async () => {
  const { reportAssistantParams } = await import('../../src/features/reports/report-assistant-context.ts')
  const edition = { versionRef: 'report-version/first', scopeId: 'ORG', snapshotId: 'original-snapshot' }
  const whole = reportAssistantParams(edition)
  assert.equal(whole.get('reportVersion'), edition.versionRef)
  assert.equal(whole.get('scope'), edition.scopeId)
  assert.equal(whole.get('snapshot'), edition.snapshotId)
  assert.equal(whole.has('reportSelection'), false)
  const part = reportAssistantParams(edition, '  بخشی از گزارش  ')
  assert.equal(part.get('reportSelection'), 'بخشی از گزارش')
  assert.equal(reportAssistantParams(edition, 'x'.repeat(1201)).has('reportSelection'), false)
})
