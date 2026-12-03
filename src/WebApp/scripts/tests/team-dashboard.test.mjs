import assert from 'node:assert/strict'
import { test } from 'node:test'
import reference from '../../src/features/dashboard/fixtures/scoped-reference-data.json' with { type: 'json' }
import { readScopedDashboardFixture } from '../../src/features/dashboard/fixtures/scoped-dashboard-data.ts'
import { selectReferenceSnapshot } from '../../src/features/dashboard/fixtures/senior-dashboard-data.ts'

const beforeId = selectReferenceSnapshot(null, true).selected.snapshotId
const lateDate = '2026-09-26'

function dataFor(scope, date = null, beforeArrival = false) {
  const { selected } = selectReferenceSnapshot(date, beforeArrival)
  return readScopedDashboardFixture(scope, selected, [], beforeId)
}

function metric(data, id) {
  const found = data.metrics.find((item) => item.id === id)
  assert.ok(found, id)
  return found
}

test('Team snapshots preserve registered values, windows, and informational evaluations', () => {
  const enterprise = dataFor('T_ENT')
  const marketing = dataFor('T_DIG')
  const marketplace = dataFor('T_MKT')
  for (const [data, id, window, value] of [
    [enterprise, 'K_ENT_WINRATE_30D', 'rolling30', '23.5'],
    [enterprise, 'K_ENT_CONTRACT_MTD', 'month-to-date', '2939.4'],
    [marketing, 'K_DIG_CPL_7D', 'rolling7', '1320'],
    [marketing, 'K_DIG_SPEND', 'day', '23.0'],
    [marketplace, 'K_MKT_REV', 'day', '50.9'],
    [dataFor('T_WH'), 'K_WH_BACKLOG', 'history', '61'],
    [enterprise, 'K_TASK_OVERDUE_T_ENT', 'history', '0'],
  ]) {
    const result = metric(data, id)
    assert.equal(result.window, window)
    assert.deepEqual(result.reference, { value, status: 'available' })
  }
  for (const [data, id, direction] of [
    [enterprise, 'K_ENT_CONTRACT_MTD', 1], [marketing, 'K_DIG_SPEND', -1], [marketplace, 'K_MKT_REV', 1],
  ]) {
    assert.deepEqual(metric(data, id).evaluation, { kind: 'informational', direction, status: null })
  }
  assert.deepEqual(metric(dataFor('T_WH', '2026-07-23'), 'K_WH_DAMAGE_RATE').reference,
    { status: 'not-computable', value: null })
})

test('Team weekday baselines use prior weekdays and preserve unavailable evaluations', () => {
  const first = metric(dataFor('T_DIG', '2026-07-23'), 'K_DIG_LEADS')
  assert.deepEqual(first.reference, { status: 'available', value: '21' })
  assert.deepEqual(first.evaluation, {
    kind: 'weekday-baseline', direction: 1, baseline: null, adverseDeviationLimit: 40, status: null,
  })

  const marketing = metric(dataFor('T_DIG'), 'K_DIG_LEADS')
  assert.equal(marketing.evaluation.baseline, 20.5)
  assert.equal(marketing.evaluation.status, 'normal')
  const response = metric(dataFor('T_RSP', lateDate), 'K_RSP_TICKETS')
  assert.deepEqual(response.evaluation, {
    kind: 'weekday-baseline', direction: -1, baseline: 53.5, adverseDeviationLimit: 35, status: 'warning',
  })

  const holiday = reference.holidays.find((date) => date > '2026-08-20')
  assert.ok(holiday)
  const view = readScopedDashboardFixture('T_DIG', { ...selectReferenceSnapshot(null, false).selected,
    referenceDate: holiday }, [], beforeId)
  const holidayLeads = metric(view, 'K_DIG_LEADS')
  assert.equal(holidayLeads.reference.status, 'available')
  assert.equal(holidayLeads.evaluation.status, null)
})

test('Marketplace history starts on day 75 and comparison uses only complete active periods', () => {
  assert.deepEqual(dataFor('T_MKT', '2026-10-04').metrics, [])
  const first = dataFor('T_MKT', '2026-10-05')
  assert.equal(first.historyStart, '2026-10-05')
  assert.equal(metric(first, 'K_MKT_ORDERS').evaluation.baseline, null)
  assert.equal(metric(first, 'K_MKT_ORDERS').reference.value, '36')
  const latest = metric(dataFor('T_MKT'), 'K_MKT_ORDERS')
  const all = latest.series.find(({ range }) => range === 0)
  assert.equal(all.rows.length, 16)
  assert.equal(all.rows[0].date, '2026-10-05')
  const weekly = latest.series.find(({ range }) => range === 7)
  assert.equal(weekly.hasPrevious, true)
  assert.ok(weekly.rows.every(({ previousDate }) => previousDate >= '2026-10-05'))
  assert.equal(latest.series.find(({ range }) => range === 14).hasPrevious, false)
})

test('IN06 activates on the D+1 report morning for the Response KPI only', () => {
  const revised = metric(dataFor('T_RSP'), 'K_RSP_FRT_MED')
  assert.deepEqual(revised.evaluation, {
    kind: 'threshold', direction: -1, target: 2, warning: 4, critical: 5, status: 'normal',
  })
  assert.equal(metric(dataFor('T_RSP', lateDate), 'K_RSP_FRT_MED').evaluation.warning, 3)
  assert.equal(metric(dataFor('U_SUP'), 'K_SUP_FRT_MED').evaluation.warning, 3)

  for (const [referenceDate, revisionMorning, warning] of [
    ['2026-10-07', '2026-10-08', 3], ['2026-10-08', '2026-10-09', 4],
  ]) {
    const snapshot = { referenceDate, dataCutoff: referenceDate, revisionMorning, snapshotId: 'boundary-check' }
    const view = readScopedDashboardFixture('T_RSP', snapshot, [], beforeId)
    assert.equal(metric(view, 'K_RSP_FRT_MED').evaluation.warning, warning)
  }
})

test('day 66 restatement keeps missing-source gaps, valid zero, and correction IDs distinct', () => {
  for (const [scope, values] of [
    ['T_WH', { K_WH_DAMAGE_RATE: '0.94', K_WH_INSPECT_MED: '11.50' }],
    ['T_RSP', { K_RSP_FRT_MED: '16.98', K_RSP_FRT_2H_PCT: '0.0', K_RSP_TICKETS: '81',
      K_RSP_BACKLOG: '37', K_RSP_CSAT: '3.82' }],
    ['T_CMP', { K_CMP_RES_48H_PCT: '94.7', K_CMP_RES_MED: '28.08', K_CMP_TICKETS: '23', K_CMP_BACKLOG: '33' }],
  ]) {
    const before = dataFor(scope, lateDate, true)
    const after = dataFor(scope, lateDate)
    assert.deepEqual(before.correctedMetricIds, [])
    assert.deepEqual(after.correctedMetricIds, Object.keys(values))
    for (const [id, value] of Object.entries(values)) {
      const gap = metric(before, id)
      assert.deepEqual(gap.reference, { status: 'missing-source', value: null })
      assert.equal(gap.evaluation.status, null)
      assert.ok(gap.series.every(({ rows }) => rows.at(-1).current.status === 'missing-source'))
      assert.deepEqual(metric(after, id).reference, { status: 'available', value })
    }
  }
  const before = metric(dataFor('T_ENT', lateDate, true), 'K_ENT_CONTRACT_MTD')
  const after = dataFor('T_ENT', lateDate)
  assert.equal(before.reference.value, '517.5')
  assert.equal(metric(after, before.id).reference.value, '505.2')
  assert.deepEqual(after.correctedMetricIds, [before.id])
})
