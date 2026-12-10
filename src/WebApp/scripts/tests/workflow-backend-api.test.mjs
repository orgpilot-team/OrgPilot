import test from 'node:test'
import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { isOfficialRatioMidpoint } from '../workflow-parity-rounding.mjs'
import { createWorkflowBackendAdapter } from '../../src/features/workflow-control/workflow-backend-api.ts'
import { dashboardAccessKey } from '../../src/shared/session/account-session.ts'
import { requestForObservationDate, requestForSnapshot } from '../../src/features/workflow-control/workflow-investigation-selection.ts'

const raw = JSON.parse(await readFile(new URL('../../src/features/workflow-control/fixtures/workflow-reference-data.json', import.meta.url), 'utf8'))
const selection = structuredClone(raw.snapshots.at(-1))
selection.provenance = { kind: 'backend' }
for (const workflow of selection.workflows) {
  for (const stage of workflow.stages) stage.recordSelections = []
}
const scopeId = selection.organizationScopeId
const session = {
  managerId: 'M01', canManageAccounts: false, antiforgeryToken: 'test',
  pageAccess: 'authorized', capabilities: ['dashboard', 'workflow-control'],
  dashboard: {
    role: 'seniorManager', managedScopeType: 'organization', scopeId,
    organizationVersion: selection.versions.organization, policyVersion: 'policy-v1',
    snapshotId: selection.snapshot.id,
    // The ordinary senior dashboard only exposes its root and direct units.
    visibleScopes: [...new Set([scopeId, ...Object.values(selection.populations).map(p => p.scopeId)])]
      .filter(id => id === scopeId || id.startsWith('U_'))
      .map(id => ({ id, parentId: id === scopeId ? null : scopeId })),
  },
}
const envelope = {
  snapshot: { id: selection.snapshot.id, organizationVersion: selection.versions.organization, policyVersion: 'policy-v1' },
  scopeId, cutoff: selection.snapshot.observationDate,
  queryId: '00000000-0000-0000-0000-000000000001', outcome: 'available', stages: [],
  controlRoom: { selection, availableSnapshots: [selection.snapshot] },
}
test('production adapter enforces session and pin, never falls back to fixtures', async t => {
  let response = envelope
  let account = session
  let status = 200
  let reads = 0
  t.mock.method(globalThis, 'fetch', async url => {
    if (String(url).startsWith('/api/account/session')) return Response.json(account)
    const parsed = new URL(String(url), 'https://test.invalid')
    assert.equal(parsed.pathname, '/api/account/dashboard/workflows')
    assert.equal(parsed.searchParams.get('scopeId'), scopeId)
    assert.equal(parsed.searchParams.get('expectedSnapshotId'), session.dashboard.snapshotId)
    reads++
    return Response.json(response, { status })
  })
  const adapter = createWorkflowBackendAdapter(dashboardAccessKey(session))
  const signal = new AbortController().signal
  assert.ok(Object.values(selection.populations).some(p => !session.dashboard.visibleScopes.some(s => s.id === p.scopeId)))
  assert.equal((await adapter.read({}, signal)).kind, 'available')
  response = { ...envelope, snapshot: { ...envelope.snapshot, id: 'foreign-snapshot' } }
  assert.equal((await adapter.read({}, signal)).kind, 'invalid')
  response = { ...envelope, controlRoom: null }
  assert.equal((await adapter.read({}, signal)).kind, 'missing')
  response = envelope
  status = 503
  assert.equal((await adapter.read({}, signal)).kind, 'unavailable')
  account = { ...session, capabilities: ['dashboard'] }
  const previous = reads
  assert.equal((await adapter.read({}, signal)).kind, 'unauthorized')
  assert.equal(reads, previous)
  assert.equal((await adapter.readRecords({}, signal)).kind, 'unavailable')
})

test('original and restated snapshots of one day are independently selectable', () => {
  const original = { ...selection.snapshot, id: 'original-test', revision: 'original' }
  const corrected = { ...original, id: 'corrected-test', revision: 'restated' }
  const dates = [corrected, original]
  assert.deepEqual(requestForObservationDate(dates, original.observationDate),
    { observationDate: original.observationDate, snapshotId: corrected.id })
  assert.deepEqual(requestForSnapshot(dates, original.id),
    { observationDate: original.observationDate, snapshotId: original.id })
  assert.equal(requestForSnapshot(dates, 'foreign-snapshot'), null)
})

test('historical workflow read uses current session authority and the explicit earlier pin', async t => {
  const historical = structuredClone(raw.snapshots.find(s => s.snapshot.revision === 'restated'))
  historical.provenance = { kind: 'backend' }
  for (const w of historical.workflows) for (const stage of w.stages) stage.recordSelections = []
  const historicalResponse = {
    ...envelope,
    snapshot: { id: historical.snapshot.id, organizationVersion: historical.versions.organization, policyVersion: 'historical-policy' },
    cutoff: historical.snapshot.observationDate,
    controlRoom: { selection: historical, availableSnapshots: [selection.snapshot, historical.snapshot] },
  }
  t.mock.method(globalThis, 'fetch', async url => {
    if (String(url).startsWith('/api/account/session')) return Response.json(session)
    const parsed = new URL(String(url), 'https://test.invalid')
    assert.equal(parsed.searchParams.get('expectedSnapshotId'), session.dashboard.snapshotId)
    assert.equal(parsed.searchParams.get('expectedHistoricalSnapshotId'), historical.snapshot.id)
    assert.equal(parsed.searchParams.get('dataThrough'), historical.snapshot.observationDate)
    return Response.json(historicalResponse)
  })
  const adapter = createWorkflowBackendAdapter(dashboardAccessKey(session))
  assert.equal((await adapter.read({ observationDate: historical.snapshot.observationDate,
    snapshotId: historical.snapshot.id }, new AbortController().signal)).kind, 'available')
})

test('official parity recognizes only a proved half-step with identical complete cohorts', () => {
  for (const reference of raw.snapshots.filter(s => s.snapshot.observationDate === '2026-09-26')) {
    const id = 'K_WF3_SLA_7D'
    const actual = structuredClone(reference)
    assert.equal(reference.populations[id].groups['within-sla'].value, 51)
    assert.equal(reference.populations[id].groups.eligible.value, 80)
    assert.equal(reference.results[id].reading.observation.value, 63.7)
    actual.results[id].reading.observation.value = 63.8
    assert.ok(isOfficialRatioMidpoint(actual, reference, id))
    for (const corrupt of [
      a => { a.results[id].reading.observation.value = 63.9 },
      a => { a.populations[id].groups.eligible.value = 81 },
      a => { a.populations[id].groups.excluded.value = 1 },
      a => { a.populations[id].coverage.status = 'partial' },
      a => { a.results[id].evaluation.severity = 'warning' },
      a => { a.definitions[id].precision = 2 },
      a => { a.definitions[id].kind = 'supplementary' },
      a => { a.populations[id].period.startDate = '2026-09-21' },
    ]) {
      const wrong = structuredClone(actual)
      corrupt(wrong)
      assert.equal(isOfficialRatioMidpoint(wrong, reference, id), false)
    }
    const nonTie = structuredClone(reference)
    nonTie.populations[id].groups.eligible.value = 81
    const nonTieActual = structuredClone(actual)
    nonTieActual.populations[id].groups.eligible.value = 81
    assert.equal(isOfficialRatioMidpoint(nonTieActual, nonTie, id), false)
  }
})
