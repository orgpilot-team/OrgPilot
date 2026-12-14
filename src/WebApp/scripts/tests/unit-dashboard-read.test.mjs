import assert from 'node:assert/strict'
import { test } from 'node:test'
import { clearScopedDashboardRead, finishScopedDashboardRead, startScopedDashboardRead, suspendScopedDashboardRead }
  from '../../src/features/dashboard/scoped-dashboard-read.ts'

function resultFor(referenceDate, revisionMorning) {
  return {
    kind: 'available',
    scope: { id: 'authorized-scope', name: 'واحد' },
    referenceDates: ['2026-10-20', '2026-10-05', '2026-09-26'],
    snapshot: { referenceDate, dataCutoff: referenceDate, revisionMorning, snapshotId: referenceDate },
    correctionArrivalDate: null,
    data: { children: [], metrics: [], groups: [], historyStart: null, correctedMetricIds: [] },
  }
}

test('date selection and refresh discard the previous result and ignore superseded reads', () => {
  const initial = startScopedDashboardRead(null)
  assert.equal(initial.result.kind, 'loading')
  const latest = resultFor('2026-10-20', '2026-10-21')
  const loaded = finishScopedDashboardRead(initial, initial.selection, latest)
  const selecting = startScopedDashboardRead(loaded.scope, '2026-10-05')
  assert.equal(selecting.scope, loaded.scope)
  assert.deepEqual(selecting.result, { kind: 'loading' })
  assert.equal(finishScopedDashboardRead(selecting, initial.selection, latest), selecting)

  const conflict = finishScopedDashboardRead(selecting, selecting.selection, { kind: 'conflict' })
  assert.equal(conflict.scope, loaded.scope)
  assert.deepEqual(conflict.result, { kind: 'conflict' })
  const refresh = startScopedDashboardRead(conflict.scope, conflict.selection.date)
  assert.notEqual(refresh.selection, selecting.selection)
  assert.equal(refresh.selection.date, selecting.selection.date)
  const older = resultFor(refresh.selection.date, '2026-10-06')
  assert.equal(finishScopedDashboardRead(refresh, selecting.selection, older), refresh)
  assert.equal(finishScopedDashboardRead(refresh, refresh.selection, older).result, older)
})

test('root or child access loss clears scope metadata and invalidates pending reads', () => {
  const initial = startScopedDashboardRead(null)
  const latest = resultFor('2026-10-20', '2026-10-21')
  const loaded = finishScopedDashboardRead(initial, initial.selection, latest)
  const pending = startScopedDashboardRead(loaded.scope, '2026-10-05')

  for (const kind of ['unauthenticated', 'forbidden']) {
    const invalidated = clearScopedDashboardRead(kind)
    assert.deepEqual(finishScopedDashboardRead(pending, pending.selection, { kind }), invalidated)
    assert.deepEqual(invalidated, { selection: null, scope: null, result: { kind } })
    assert.equal(finishScopedDashboardRead(invalidated, pending.selection, latest), invalidated)
  }
})

test('a same-session resume keeps the selected date and rejects a pre-suspension dashboard response', () => {
  const date = '2026-10-05'
  const pending = startScopedDashboardRead({ name: 'Unit', dates: [date] }, date)
  const result = resultFor(date, '2026-10-06')
  const settled = finishScopedDashboardRead(pending, pending.selection, result)

  for (const before of [pending, settled]) {
    const suspended = suspendScopedDashboardRead(before)
    assert.equal(suspended.scope, before.scope)
    assert.equal(suspended.selection.date, date)
    assert.equal(suspended.result.kind, 'loading')
    assert.equal(finishScopedDashboardRead(suspended, before.selection, result), suspended)
    assert.equal(finishScopedDashboardRead(suspended, suspended.selection, result).result, result)
  }

  const denied = clearScopedDashboardRead('forbidden')
  assert.equal(suspendScopedDashboardRead(denied), denied)
})
