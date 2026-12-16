import assert from 'node:assert/strict'
import test from 'node:test'
import { ProductHttpError } from '../../src/shared/api/product-http.ts'
import { readDashboardReferenceDates } from '../../src/features/dashboard/analytics/dashboard-backend-api.ts'
import { mapActions } from '../../src/features/home/senior/home-actions.ts'
import { readDecisionDetails, readHomeDecisions, readHomeHealth, readHomeReview, readHomeSignals, readImpactDetails } from '../../src/features/home/senior/home-api.ts'
import { filterDecisions, mapDecision, mapDecisionDetails } from '../../src/features/home/senior/home-decisions.ts'
import { impactChartData, mapImpactCard, mapImpactDetails } from '../../src/features/home/senior/home-impact.ts'
import { mapHealth, mapSignals, reviewTree } from '../../src/features/home/senior/home-monitoring.ts'
import { layoutHealth } from '../../src/features/home/components/organizational-health/health-layout.ts'
import { summarizeHealth } from '../../src/features/home/components/organizational-health/health-summary.ts'
import { formatHomeNumber } from '../../src/features/home/home-format.ts'

const id = '10000000-0000-0000-0000-000000000000'
const time = '2026-12-07T09:00:00Z'
const day = '2026-12-07'
const snapshot = { id: 'current', organizationVersion: 'org-1', policyVersion: 'policy-1' }
const historical = { ...snapshot, id: 'assessment-pin' }
const dashboard = {
  scopeId: 'ORG', snapshotId: snapshot.id, organizationVersion: snapshot.organizationVersion,
  policyVersion: snapshot.policyVersion, scopeDisplayName: 'Organization',
  visibleScopes: [{ id: 'ORG', parentId: null }, { id: 'UNIT', parentId: 'ORG' }],
}
const healthEvidence = {
  availability: 'evaluable', coverage: 'verified_scalar_catalog', score: '79.9999999999999999', classification: 'warning',
  healthyKpiCount: 3, warningKpiCount: 2, criticalKpiCount: 1, evaluableKpiCount: 6, applicableKpiCount: null, catalogKpiCount: 6,
}
const health = { snapshot, scopeId: 'ORG', cutoff: day, nodes: [
  { id: 'ORG', parentId: null, displayName: null, evidence: healthEvidence },
  { id: 'UNIT', parentId: 'ORG', displayName: 'Exact Name', evidence: { ...healthEvidence, score: null, classification: 'unavailable' } },
] }
const newTeam = { id: 'TEAM', parentId: 'UNIT', displayName: 'تیم مارکت‌پلیس',
  evidence: { ...healthEvidence, score: null, classification: 'unavailable', warningKpiCount: 0, criticalKpiCount: 0 } }
const signalItem = {
  id: 'signal', recipientId: 'senior', lifecycle: 'ongoing', severity: 'critical', rank: 1, priorityPosition: 2,
  scopeId: 'UNIT', ownerId: null, title: null, reading: null, unit: null, explanation: null, observedOn: null,
  members: [{ episodeId: 'episode', scopeId: 'UNIT', ownerId: 'manager', kind: 'threshold', kpiId: 'K1',
    definitionId: null, title: null, severity: 'critical', reading: '78.123456789123456789', unit: 'percent', observedOn: day,
    suppressed: false, evidence: { queryId: null, workflowObservationId: null, followUpId: null, escalationRef: null } }],
}
const signals = { snapshot, scopeId: 'ORG', recipientId: 'senior', cutoff: day, availability: 'available', coverage: 'bounded',
  counts: { total: 63, new: 1, ongoing: 61, escalated: 1 }, items: [signalItem, { ...signalItem, id: 'second', rank: 2 }] }
const metric = { kpiId: 'K1', entityId: 'UNIT', value: '20.40', comparison: 0, definitionId: 'k1-v1' }
const criterion = { target: metric, guardrail: { ...metric, kpiId: 'K2', comparison: 2 }, measurementDays: 3 }
const decision = { id, action: 'Recorded decision', cardVersion: 2, cardHash: 'card', status: 'Confirmed',
  affectedScopes: ['UNIT'], criterion, deadline: time, approverId: 'approver', feedback: null, isAuthor: true,
  canReview: false, canRevise: false, measurementStartsAt: time, tasks: [], authorId: 'author', sourceType: 'report' }
const source = { availability: 'available', type: 'report', reference: 'option-ref', reportId: 'report',
  reportVersionRef: 'published/version/7', documentRef: null, selectedOptionId: 'option', problemStatement: null,
  rationale: null, expectedImpact: null, risk: null, cost: null, confidence: null, evidenceRefs: ['recorded'], documentFragments: null }
const details = { decision, contentAvailability: 'available', authorId: 'author', authorDisplayName: null, createdAt: time,
  source, planCoverage: 'complete', visibleTaskCount: 0, historyCoverage: 'complete',
  history: [{ revision: 2, cardVersion: 2, status: 'Confirmed', reviewAction: 'Confirm', actorId: 'reviewer',
    recordedAt: time, feedback: null }] }
const parent = { id, action: null, approverId: null, contentAvailability: 'withheld' }
const task = { id: 'task', action: 'Visible task', scopeId: 'TEAM', assigneeId: 'manager', dueAt: time, status: 'InProgress',
  parentDecision: parent, prerequisiteVisibility: 'withheld', prerequisite: null, waitingForPrerequisite: true, overdue: true,
  executedAt: null, executionEvidenceRef: null,
  history: [{ actorId: 'manager', recordedAt: time, update: { commandId: 'command', status: 1, executedAt: null, evidenceReference: null } }] }
const assessment = { id: 'assessment', snapshot: historical, evaluatedThrough: day, recordedAt: time, outcome: 'insufficient_data' }
const impact = { availability: 'available', measurementState: 'assessed', scopeId: 'UNIT', snapshot, cutoff: day,
  measurementAnchor: time, latest: assessment, targetKpiId: 'K1', targetLabel: 'Target KPI', unit: 'percent',
  baseline: '19.123456789123456789', observed: null, targetValue: '20.40', observedChange: null, targetMet: null }
const impactResponse = { decisionId: id, scopeId: 'UNIT', snapshot, cutoff: day, availability: 'available',
  measurementState: 'assessed', executionRef: 'execution', measurementAnchor: time, criterion, latest: assessment,
  historyCoverage: 'authorized_lookback', history: [assessment], selected: {
    assessment, target: { kpiId: 'K1', scopeId: 'UNIT', definitionId: 'k1-v1', label: 'Target KPI', unit: 'percent',
      direction: 1, limit: '20.40', comparison: 0, queryId: 'query1' },
    targetMet: null, guardrail: { kpiId: 'K2', scopeId: 'UNIT', definitionId: null, label: null, unit: null, direction: null,
      limit: '2.5', comparison: 2, queryId: null }, guardrailObservation: null, guardrailObservedOn: null, guardrailBreached: null,
    baselineWindow: { from: '2026-12-04', through: '2026-12-06' }, measurementWindow: { from: day, through: '2026-12-09' },
    measurementDays: 3, observedChange: null, estimatedEffect: null, estimateUnit: null, method: null, confidence: null,
    assumptions: [], confounders: [], limitation: 'Recorded limitation', evidenceQueryIds: ['query1'],
    chart: { snapshot: historical, queryId: 'query1', definitionId: 'k1-v1', unit: 'percent', target: '20.40',
      measurementStartsOn: day, baseline: impact.baseline, after: null, aggregateAvailability: 'unavailable',
      observationCoverage: 'partial', observations: [{ date: '2026-12-05', value: '0' }] },
  } }
const worklist = { antiforgeryToken: null, operationalDataAvailable: true,
  worklist: { decisions: [], visibleScopes: ['ORG'], assignableManagers: [],
  canPropose: false, proposals: [] } }
const statusIs = status => error => error instanceof ProductHttpError && error.status === status
const signal = () => new AbortController().signal

test('health maps newly authorized descendants and keeps the recorded classification and counts', () => {
  const [org] = mapHealth(health)
  assert.equal(org.name, 'ORG')
  assert.equal(org.classification, 'warning')
  assert.deepEqual([org.healthyCount, org.warningCount, org.criticalCount, org.evaluableCount], [3, 2, 1, 6])
  assert.deepEqual(org.children.map(node => [node.id, node.name, node.score, node.classification, node.children]),
    [['UNIT', 'Exact Name', null, null, undefined]])
  const [revised] = mapHealth({ ...health, nodes: [...health.nodes, newTeam] })
  assert.deepEqual(revised.children[0].children, [{ id: 'TEAM', name: 'تیم مارکت‌پلیس', score: null,
    classification: null, healthyCount: 3, evaluableCount: 6, warningCount: 0, criticalCount: 0, children: undefined }])
  assert.throws(() => mapHealth({ ...health, nodes: [...health.nodes, { ...newTeam, parentId: 'UNKNOWN' }] }),
    /Disconnected Home health hierarchy/)
})

test('health averages the ten authorized nodes on 2 Mordad 1405 with equal weight', () => {
  const rows = [
    ['ORG', null], ['U_SAL', 'ORG'], ['T_DIG', 'U_SAL'], ['T_ENT', 'U_SAL'],
    ['U_OPS', 'ORG'], ['T_WH', 'U_OPS'], ['T_SHP', 'U_OPS'],
    ['U_SUP', 'ORG'], ['T_CMP', 'U_SUP'], ['T_RSP', 'U_SUP'],
  ]
  const nodes = rows.map(([id, parentId]) => ({ id, parentId, evidence: {
    ...healthEvidence, score: id === 'T_DIG' ? 75 : 100, classification: id === 'T_DIG' ? 'warning' : 'healthy',
  } }))
  const [root] = mapHealth({ ...health, nodes })
  const summaries = summarizeHealth(root)
  assert.equal(root.score, 100)
  assert.equal(root.classification, 'healthy')
  for (const [id, average, count, warnings] of [['T_DIG', 75, 1, 0], ['U_SAL', 91.67, 3, 1], ['ORG', 97.5, 10, 1]]) {
    const summary = summaries.get(id)
    assert.equal(Number(summary.average.toFixed(2)), average)
    assert.deepEqual([summary.evaluated, summary.total, summary.warnings, summary.critical, summary.attention],
      [count, count, warnings, 0, 'warning'])
  }
})

test('health excludes missing scores, includes zero and counts only direct descendant classifications', () => {
  const [root] = mapHealth({ ...health, nodes: [...health.nodes, newTeam] })
  const empty = summarizeHealth(root).get('UNIT')
  assert.deepEqual([empty.average, empty.attention, empty.evaluated, empty.total], [null, null, 0, 2])
  const team = root.children[0].children[0]
  team.score = 0
  team.classification = 'critical'
  const summaries = summarizeHealth(root)
  assert.deepEqual(summaries.get('ORG'), {
    average: root.score / 2, evaluated: 2, total: 3, warnings: 0, critical: 1, attention: 'critical',
  })
  assert.equal(summaries.get('UNIT').average, 0)
  assert.equal(summaries.get('TEAM').critical, 0)
})

test('health layout preserves parent links, spacing and positions across readings and input order', () => {
  const rows = [...health.nodes, newTeam, { ...health.nodes[1], id: 'SECOND' }]
  const layout = nodes => layoutHealth(mapHealth({ ...health, nodes })[0]).points
  const positions = nodes => layout(nodes).map(({ node, parent, x, y }) => [node.id, parent?.node.id, x, y])
  assert.deepEqual(positions(rows), positions(rows.toReversed().map(row => ({ ...row, evidence: healthEvidence }))))
  const points = layout(rows)
  assert.equal(points.length, rows.length)
  assert.equal(points.find(point => point.node.id === 'TEAM').parent.node.id, 'UNIT')
  assert.deepEqual([points[0].x, points[0].y], [0, 0])
  for (const [index, point] of points.entries()) {
    for (const other of points.slice(0, index)) {
      assert.ok(Math.hypot(point.x - other.x, point.y - other.y) >= (point.size + other.size) / 2 + 24)
    }
  }
})

test('signals preserve ranked groups, exact member readings and separate bounded totals', () => {
  const result = mapSignals(signals)
  assert.deepEqual(result.signals.map(item => item.id), ['signal', 'second'])
  assert.equal(result.bounded, true)
  assert.deepEqual(result.counts, { total: 63, new: 1, ongoing: 61, escalated: 1 })
  assert.equal(result.signals[0].value, null)
  assert.equal(result.signals[0].explanation, null)
  assert.equal(result.signals[0].members[0].value, '78.123456789123456789')
  assert.equal(formatHomeNumber(result.signals[0].members[0].value), '۷۸٫۱۲۳۴۵۶۷۸۹۱۲۳۴۵۶۷۸۹')
  assert.deepEqual(mapSignals({ ...signals, items: [], counts: null, coverage: 'unavailable' }),
    { signals: [], counts: null, bounded: false })
  const zero = { total: 0, new: 0, ongoing: 0, escalated: 0 }
  assert.deepEqual(mapSignals({ ...signals, items: [], counts: zero, coverage: 'complete' }),
    { signals: [], counts: zero, bounded: false })
})

test('My Decisions uses isAuthor across every review state', () => {
  const statuses = ['Pending', 'Confirmed', 'Rejected', 'RevisionRequested']
  const cards = statuses.map(status => mapDecision({ ...decision, id: status, status }))
  cards.push(mapDecision({ ...decision, id: 'other', isAuthor: false }))
  assert.deepEqual(filterDecisions(cards, 'mine').map(item => item.status), statuses)
  assert.deepEqual(filterDecisions(cards, 'Confirmed').map(item => item.id), ['Confirmed', 'other'])
})

test('decision details display only recorded provenance and never expose assignment-only card fields', () => {
  const visible = mapDecisionDetails(details)
  assert.equal(visible.evidence.reportVersionRef, source.reportVersionRef)
  assert.equal(visible.history[0].actor, 'reviewer')
  assert.equal(visible.rationale, null)
  assert.match(visible.execution.targetCondition, /^بیشتر از /)
  const withheld = mapDecisionDetails({ ...details, contentAvailability: 'withheld',
    decision: { ...decision, tasks: [task], isAuthor: false } })
  assert.equal(withheld.proposer, null)
  assert.equal(withheld.evidence.reportVersionRef, undefined)
  assert.equal(withheld.execution.tasks.length, 1)
  assert.deepEqual(withheld.history, [])
})

test('actions retain overdue, recorded history and three prerequisite states with parent redaction', () => {
  const visible = { ...task, id: 'task-2', prerequisiteVisibility: 'visible', prerequisite: {
    id: 'prior', action: 'Visible prerequisite', scopeId: 'TEAM', assigneeId: 'manager', dueAt: time, status: 'Scheduled',
  } }
  const absent = { ...task, id: 'task-3', prerequisiteVisibility: 'none', waitingForPrerequisite: false }
  const [first, second, third] = mapActions([{ ...decision, tasks: [task, visible, absent] }])
  assert.deepEqual(first.decision, { id, withheld: true, title: null, proposer: null, approver: null })
  assert.equal(first.overdue, true)
  assert.deepEqual(first.history.map(event => event.status), ['InProgress'])
  assert.equal(first.prerequisiteVisibility, 'withheld')
  assert.equal(first.prerequisite, undefined)
  assert.equal(second.prerequisite.id, 'prior')
  assert.equal(third.prerequisiteVisibility, 'none')
})

test('impact separates persisted outcomes, window state, target achievement and estimated effect', () => {
  const card = mapImpactCard({ ...decision, homeImpact: impact })
  assert.equal(card.outcome, 'insufficient_data')
  assert.equal(card.kpi.baseline, impact.baseline)
  assert.equal(card.kpi.observed, null)
  assert.equal(card.kpi.achievement, 'unavailable')
  for (const measurementState of ['awaiting_execution', 'awaiting_measurement', 'assessment_unavailable']) {
    const pending = mapImpactCard({ ...decision, homeImpact: { ...impact, latest: { ...assessment, outcome: 'too_early' },
      measurementState } })
    assert.equal(pending.outcome, measurementState)
    assert.equal(pending.recordedOutcome, 'too_early')
  }
  assert.equal(mapImpactCard({ ...decision, homeImpact: { ...impact, availability: 'withheld' } }), null)
  assert.equal(mapImpactCard({ ...decision, action: null, homeImpact: impact }), null)
  const selected = mapImpactDetails(card, impactResponse)
  assert.equal(selected.history[0].observed, null)
  assert.equal(selected.assessmentSnapshotId, historical.id)
  assert.equal(selected.measurement.start, time)
  assert.deepEqual(selected.kpi.observations, [{ date: '2026-12-05', value: '0' }])
  assert.equal(selected.kpi.aggregateAvailable, false)
  const updated = mapImpactDetails(card, { ...impactResponse, selected: {
    ...impactResponse.selected, observedChange: '2.5', estimatedEffect: '1.5', estimateUnit: 'percentage points',
  } })
  assert.deepEqual(updated.kpi.change, { value: '2.5', unit: 'percent' })
  assert.deepEqual(updated.methodology.estimatedEffect, { value: '1.5', unit: 'percentage points' })
  assert.deepEqual([0, 1, 2, 3].map(comparison => mapImpactCard({ ...decision, homeImpact: impact,
    criterion: { ...criterion, target: { ...metric, comparison } } }).kpi.target.operator),
  ['greaterThan', 'atLeast', 'lessThan', 'atMost'])
})

test('impact charts break lines at missing dates and require verified aggregates for the comparison', () => {
  const kpi = mapImpactDetails(mapImpactCard({ ...decision, homeImpact: impact }), impactResponse).kpi
  assert.equal(impactChartData(kpi, time), null)
  const trend = impactChartData({ ...kpi, observations: [...kpi.observations, { date: day, value: '1.5' }] }, time)
  assert.equal(trend.hasTrend, true)
  assert.deepEqual(trend.trend.map(row => row.date), ['2026-12-05', day])
  assert.deepEqual(trend.points, [
    [Date.parse('2026-12-05'), 0], [Date.parse('2026-12-06'), null], [Date.parse(day), 1.5],
  ])
  assert.equal(impactChartData({ ...kpi, observed: '0' }, time), null)
  const aggregate = impactChartData({ ...kpi, observed: '0', aggregateAvailable: true }, time)
  assert.equal(aggregate.hasTrend, false)
  assert.equal(aggregate.observed, 0)
})

test('analytics reject responses for a stale Snapshot or a different recipient', async t => {
  const fetch = t.mock.method(globalThis, 'fetch', async (path, options) => {
    assert.match(path, /expectedSnapshotId=current$/)
    assert.equal(options.credentials, 'same-origin')
    return Response.json(path.includes('/health') ? { ...health, snapshot: historical } : signals)
  })
  await assert.rejects(readHomeHealth(dashboard, signal()), statusIs(409))
  await assert.rejects(readHomeSignals(dashboard, 'different-manager', signal()), statusIs(403))
  assert.equal(fetch.mock.callCount(), 2)
})

test('Home uses Dashboard discovery to bind available dates to the active cutoff', async t => {
  const entry = { dataThrough: '2026-12-06', snapshot: historical, versionKind: 'as_reported', restatementReason: null }
  let dateEntry = entry
  t.mock.method(globalThis, 'fetch', async path => {
    const url = new URL(path, 'https://test.invalid')
    assert.equal(url.searchParams.get('expectedSnapshotId'), snapshot.id)
    const context = { snapshot, scopeId: dashboard.scopeId }
    if (url.pathname.endsWith('/catalog')) return Response.json({ ...context, cutoff: day, items: [] })
    assert.equal(url.pathname, '/api/account/dashboard/dates')
    assert.equal(url.searchParams.get('through'), day)
    return Response.json({ ...context, from: url.searchParams.get('from'), through: day, dates: [dateEntry] })
  })
  const available = await readDashboardReferenceDates(dashboard, signal())
  assert.equal(available.cutoff, day)
  assert.deepEqual(available.dates.get(day).snapshot, snapshot)
  assert.deepEqual(available.dates.get(entry.dataThrough), entry)
  dateEntry = { ...entry, dataThrough: '2026-12-08' }
  await assert.rejects(readDashboardReferenceDates(dashboard, signal()), /differs from the authorized pin/)
})

test('historical monitoring sends both pins and rejects data from a different cutoff or policy', async t => {
  const date = { dataThrough: '2026-12-06', snapshot: { ...historical, organizationVersion: 'org-before' },
    versionKind: 'as_reported', restatementReason: null }
  const historicalHealth = { ...health, cutoff: date.dataThrough, snapshot: date.snapshot }
  const historicalSignals = { ...signals, cutoff: date.dataThrough, snapshot: date.snapshot }
  let healthResponse = historicalHealth
  let signalsResponse = historicalSignals
  const controller = new AbortController()
  t.mock.method(globalThis, 'fetch', async path => {
    const url = new URL(path, 'https://test.invalid')
    assert.deepEqual(Object.fromEntries(url.searchParams), {
      expectedSnapshotId: snapshot.id, dataThrough: date.dataThrough, expectedHistoricalSnapshotId: date.snapshot.id,
    })
    return Response.json(url.pathname.endsWith('/health') ? healthResponse : signalsResponse)
  })
  assert.deepEqual(await readHomeHealth(dashboard, controller.signal, date), historicalHealth)
  assert.deepEqual(await readHomeSignals(dashboard, 'senior', controller.signal, date), historicalSignals)
  healthResponse = { ...historicalHealth, cutoff: day }
  await assert.rejects(readHomeHealth(dashboard, controller.signal, date), statusIs(409))
  signalsResponse = { ...historicalSignals, snapshot: { ...date.snapshot, policyVersion: 'other' } }
  await assert.rejects(readHomeSignals(dashboard, 'senior', controller.signal, date), statusIs(409))
  controller.abort()
  await assert.rejects(readHomeHealth(dashboard, controller.signal, date), { name: 'AbortError' })
})

test('loading an empty worklist uses one pinned read and an Impact conflict falls back to decisions only', async t => {
  const paths = []
  t.mock.method(globalThis, 'fetch', async path => {
    paths.push(path)
    if (paths.length === 2) return new Response(null, { status: 409 })
    return Response.json(worklist)
  })
  assert.deepEqual(await readHomeDecisions(dashboard, signal()), { decisions: [], operationalDataAvailable: true })
  const fallback = await readHomeDecisions(dashboard, signal())
  assert.deepEqual(fallback.decisions, [])
  assert.equal(fallback.impactError.status, 409)
  assert.deepEqual(paths, [
    '/api/account/decisions?includeHomeImpact=true&expectedSnapshotId=current',
    '/api/account/decisions?includeHomeImpact=true&expectedSnapshotId=current', '/api/account/decisions',
  ])
})

test('an unsupported operational worklist stays distinct from a supported empty worklist', async t => {
  t.mock.method(globalThis, 'fetch', async () => Response.json({ ...worklist, operationalDataAvailable: false }))
  assert.deepEqual(await readHomeDecisions(dashboard, signal()), { decisions: [], operationalDataAvailable: false })
})

test('the worklist does not retry denied or canceled reads', async t => {
  let status = 401
  const fetch = t.mock.method(globalThis, 'fetch', async () => new Response(null, { status }))
  await assert.rejects(readHomeDecisions(dashboard, signal()), statusIs(401))
  status = 403
  await assert.rejects(readHomeDecisions(dashboard, signal()), statusIs(403))
  const canceled = new AbortController()
  canceled.abort()
  await assert.rejects(readHomeDecisions(dashboard, canceled.signal), { name: 'AbortError' })
  assert.equal(fetch.mock.callCount(), 3)
})

test('detail requests distinguish a missing card and keep exact selected assessment and Snapshot identities', async t => {
  let response = impactResponse
  t.mock.method(globalThis, 'fetch', async path => {
    if (!path.includes('/impact')) return new Response(null, { status: 404 })
    assert.equal(path, `/api/account/decisions/${id}/impact?expectedSnapshotId=current&assessmentId=assessment`)
    return Response.json(response)
  })
  await assert.rejects(readDecisionDetails(id, signal()), statusIs(404))
  assert.equal((await readImpactDetails(dashboard, id, 'assessment', signal())).selected.assessment.id, 'assessment')
  response = { ...impactResponse, selected: { ...impactResponse.selected,
    chart: { ...impactResponse.selected.chart, snapshot } } }
  await assert.rejects(readImpactDetails(dashboard, id, 'assessment', signal()), statusIs(409))
})

test('Home review keeps direct status, descendant attention and absent team detail separate', () => {
  const review = { score: 100, healthy: 2, warning: 0, critical: 0, metrics: [] }
  const [root] = reviewTree({ scopeId: 'ORG', nodes: [
    { id: 'ORG', parentId: null, classification: 'healthy', review },
    { id: 'TEAM', parentId: 'ORG', classification: 'warning',
      review: { ...review, score: 60, warning: 1, metrics: null } },
  ] })
  const summary = summarizeHealth(root).get('ORG')
  assert.equal(root.classification, 'healthy')
  assert.equal(root.children[0].review.metrics, null)
  assert.equal(summary.attention, 'warning')
  assert.equal(summary.average, 80)
  assert.equal(summary.critical, 0)
})

test('Home review rejects an unrelated recipient or retained feed and a stale snapshot', async t => {
  let payload = { scopeId: 'ORG', recipientId: 'other', snapshot, cutoff: day, nodes: [] }
  t.mock.method(globalThis, 'fetch', async () => Response.json(payload))
  const load = () => readHomeReview(dashboard, 'M01', new AbortController().signal)
  await assert.rejects(load(), statusIs(403))
  payload = { ...payload, recipientId: 'M01', retained: { recipientId: 'other' } }
  await assert.rejects(load(), statusIs(403))
  payload = { ...payload, retained: null, snapshot: historical }
  await assert.rejects(load(), statusIs(409))
})
