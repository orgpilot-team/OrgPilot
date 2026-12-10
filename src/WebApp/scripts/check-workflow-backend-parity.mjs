// Compare real Worker output with the independently extracted SQLite reference for the same day.
import assert from 'node:assert/strict'
import { readFile } from 'node:fs/promises'
import { isOfficialRatioMidpoint } from './workflow-parity-rounding.mjs'
import { isWorkflowSnapshot } from '../src/features/workflow-control/workflow-control-validation.ts'
import primary from '../src/features/workflow-control/workflow-primary-metrics.json' with { type: 'json' }

const [file] = process.argv.slice(2)
assert.ok(file, 'Pass the actual Worker projection')
const actual = JSON.parse(await readFile(file, 'utf8'))
const { snapshots } = JSON.parse(await readFile(new URL('../src/features/workflow-control/fixtures/workflow-reference-data.json', import.meta.url), 'utf8'))
const expected = snapshots.find(s => s.snapshot.observationDate === actual.snapshot.observationDate &&
  s.snapshot.revision === actual.snapshot.revision)
assert.ok(expected, 'Same-date independent fixture exists')
const issues = []
function check(label, run) {
  try { run() } catch (error) {
    issues.push(label + ': ' + (error instanceof Error ? error.message : String(error)))
  }
}
check('contract validator', () => assert.ok(isWorkflowSnapshot(actual), 'Actual Worker payload satisfies the final frontend consumption validator'))
assert.equal(actual.provenance.kind, 'backend')
assert.deepEqual(actual.snapshot.sourceArrivalCutoff, expected.snapshot.sourceArrivalCutoff)
assert.equal(actual.snapshot.eventCutoffExclusive, expected.snapshot.eventCutoffExclusive)
let verified = 0
const equalValue = (actualValue, expectedValue, label) => {
  if (expectedValue === null) {
    assert.equal(actualValue, null, label)
  } else {
    assert.equal(typeof actualValue, 'number', label)
    assert.ok(Math.abs(actualValue - expectedValue) <= 1e-5, label + ': ' + actualValue + ' != ' + expectedValue)
  }
  verified++
}
const roundingNotes = new Set()
function equalObservation(resultId, label) {
  const observed = actual.results[resultId].reading.observation.value
  const reference = expected.results[resultId].reading.observation.value
  if (observed !== reference && isOfficialRatioMidpoint(actual, expected, resultId)) {
    if (!roundingNotes.has(resultId)) {
      console.log('PASS exact cohort midpoint: ' + resultId + ' SQLite=' + reference +
        ', PostgreSQL=' + observed + ' (same counts, precision and severity)')
      roundingNotes.add(resultId)
    }
    verified++
    return
  }
  equalValue(observed, reference, label)
}
for (const workflow of expected.workflows) {
  check(workflow.id + ' summary and stages', () => {
  const w = actual.workflows.find(w => w.id === workflow.id)
  assert.ok(w, workflow.id)
  const kpi = expected.results[workflow.kpiResultId]
  const actualKpi = actual.results[w.kpiResultId]
  equalObservation(workflow.kpiResultId, workflow.id + ' official SLA')
  assert.equal(actualKpi.reading.observation.availability, kpi.reading.observation.availability, workflow.id + ' SLA availability')
  assert.equal(actualKpi.evaluation.severity, kpi.evaluation.severity, workflow.id + ' official severity')
  assert.deepEqual(actualKpi.reading.numeratorGroupId, kpi.reading.numeratorGroupId, workflow.id + ' numerator reference')
  assert.deepEqual(actualKpi.reading.denominatorGroupId, kpi.reading.denominatorGroupId, workflow.id + ' denominator reference')
  for (const stage of workflow.stages) {
    const s = w.stages.find(s => s.id === stage.id)
    assert.ok(s, stage.id)
    assert.equal(s.bottlenecks[0].outcome, stage.bottlenecks[0].outcome, stage.id + ' bottleneck')
    assert.equal(s.health.severity, stage.health.severity, stage.id + ' health')
    assert.deepEqual(s.recordSelections, [])
    for (const metric of primary[stage.id]) {
      assert.ok(s.rows.some(row => actual.results[row.resultId].metricId === metric && !actual.results[row.resultId].dimension),
        stage.id + ' primary ' + metric)
    }
    for (const key of ['daily', 'closing']) {
      const expectedPopulation = expected.populations[stage.id + ':' + key]
      if (!expectedPopulation) continue
      const actualPopulation = actual.populations[stage.id + ':' + key]
      assert.ok(actualPopulation, stage.id + ':' + key)
      for (const [group, observation] of Object.entries(expectedPopulation.groups)) {
        const measured = actualPopulation.groups[group]
        assert.ok(measured, stage.id + ':' + key + ':' + group)
        equalValue(measured.value, observation.value, stage.id + ':' + key + ':' + group)
        assert.equal(measured.availability, observation.availability, stage.id + ':' + key + ':' + group + ' availability')
      }
    }
  }
  })
}
// Every reference population, including official cohorts and supplementary breakdowns,
// is compared independently. Do not equate missing evidence to zero.
for (const [id, population] of Object.entries(expected.populations)) {
  check(id + ' population', () => {
  const measured = actual.populations[id]
  assert.ok(measured, id + ' population')
  assert.equal(measured.scopeId, population.scopeId, id + ' scope')
  assert.equal(measured.grain, population.grain, id + ' grain')
  assert.deepEqual(measured.period, population.period, id + ' period')
  for (const [group, observation] of Object.entries(population.groups)) {
    const value = measured.groups[group]
    assert.ok(value, id + ':' + group)
    equalValue(value.value, observation.value, id + ':' + group)
    assert.equal(value.availability, observation.availability, id + ':' + group + ' availability')
  }
  })
}
for (const [id, result] of Object.entries(expected.results)) {
  check(id + ' result', () => {
  const measured = actual.results[id]
  assert.ok(measured, id + ' result')
  assert.equal(measured.metricId, result.metricId, id + ' metric')
  assert.equal(measured.populationId, result.populationId, id + ' population reference')
  assert.deepEqual(measured.dimension, result.dimension, id + ' dimension')
  assert.equal(measured.contributingGroupId, result.contributingGroupId, id + ' contributing group')
  assert.equal(measured.reading.kind, result.reading.kind, id + ' reading kind')
  if (result.reading.kind === 'scalar') {
    equalObservation(id, id + ' observation')
    assert.equal(measured.reading.observation.availability, result.reading.observation.availability, id + ' availability')
    assert.equal(measured.reading.numeratorGroupId, result.reading.numeratorGroupId, id + ' numerator')
    assert.equal(measured.reading.denominatorGroupId, result.reading.denominatorGroupId, id + ' denominator')
    assert.deepEqual(measured.reading.inputs, result.reading.inputs, id + ' inputs')
  }
  assert.equal(measured.evaluation.severity, result.evaluation.severity, id + ' severity')
  })
}
if (issues.length) {
  console.error('FAIL parity ' + actual.snapshot.observationDate + ' ' + actual.snapshot.revision + ': ' + issues.length + ' checks')
  for (const issue of issues) console.error(issue)
  process.exitCode = 1
} else console.log('PASS actual Worker / frontend reference: ' + actual.snapshot.observationDate + ' ' + actual.snapshot.revision + ': 12 stages and ' + verified + ' aggregate values')
