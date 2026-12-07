import assert from 'node:assert/strict'
import { before, test } from 'node:test'
import { fileURLToPath } from 'node:url'
import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { build } from 'vite'
import fixture from '../../src/features/workflow-control/fixtures/workflow-reference-data.json' with { type: 'json' }
import { workflowStageIds } from '../../src/features/workflow-control/workflow-control-model.ts'
import { requestForObservationDate, selectedStage, stageTabIndex } from '../../src/features/workflow-control/workflow-investigation-selection.ts'

const latest = fixture.snapshots.at(-1)
const number = new Intl.NumberFormat('fa-IR')
const noop = () => {}
let WorkflowInvestigation

before(async () => {
  const nodeEnv = process.env.NODE_ENV
  let output
  try {
    output = await build({
      root: fileURLToPath(new URL('../../', import.meta.url)),
      configFile: false,
      logLevel: 'silent',
      build: {
        ssr: 'src/features/workflow-control/WorkflowInvestigation.tsx',
        write: false,
        rollupOptions: { output: { paths: (id) => import.meta.resolve(id) } },
      },
    })
  } finally {
    // Use the same React runtime for rendering and for the compiled component.
    if (nodeEnv === undefined) delete process.env.NODE_ENV
    else process.env.NODE_ENV = nodeEnv
  }
  const entry = output.output.find((item) => item.type === 'chunk' && item.isEntry)
  const url = `data:text/javascript;base64,${Buffer.from(entry.code).toString('base64')}`
  const component = await import(url)
  WorkflowInvestigation = component.default
})

function render(workflowId, stageId, snapshot = latest) {
  return renderToStaticMarkup(createElement(WorkflowInvestigation, {
    workflows: snapshot?.workflows ?? null,
    workflowId, stageId, onSelectWorkflow: noop, onSelectStage: noop,
  }))
}

test('each workflow exposes its registered stages in RTL order and associates every tab with a panel', () => {
  for (const [workflowId, stages] of Object.entries(workflowStageIds)) {
    for (const active of stages) {
      const html = render(workflowId, active)
      const tabs = [...html.matchAll(/<button\b[^>]*role="tab"[^>]*>/g)].map(([tab]) => tab)
      assert.equal(tabs.length, stages.length)
      assert.equal((html.match(/aria-pressed=/g) ?? []).length, 3)
      assert.equal((html.match(/aria-pressed="true"/g) ?? []).length, 1)
      for (const [i, tab] of tabs.entries()) {
        const stage = stages[i]
        const selected = stage === active
        assert.ok(tab.includes(`-tab-${stage}"`), tab)
        assert.ok(tab.includes(`aria-selected="${selected}"`), tab)
        assert.ok(tab.includes(`tabindex="${selected ? 0 : -1}"`), tab)
        const panel = tab.match(/aria-controls="([^"]+)"/)[1]
        assert.ok(html.includes(`id="${panel}"`), panel)
      }
      assert.equal((html.match(/class="workflow-evidence-footer"/g) ?? []).length, 1)
    }
  }
  assert.match(render('WF1', 'WF1.5'), /data-optional="true"/)
  assert.match(render('WF2', 'WF2.1'), /حل مستقیم پس از پاسخ اول، بدون بازرسی انبار/)
  assert.doesNotMatch(render('WF3', 'WF3.2'), /حل مستقیم پس از پاسخ اول/)
})

test('evidence uses the promised deadline, optional follow-up and abandoned-lead populations', () => {
  const promised = render('WF1', 'WF1.4')
  assert.match(promised, /تعهد تحویل/)
  assert.match(promised, /طبق وعدهٔ همان سفارش/)
  assert.match(promised, /هدف زمانی<\/dt><dd><strong>۲۴ ساعت/)
  assert.doesNotMatch(promised, /مهلت نهایی<\/dt><dd><strong>۲۴ ساعت/)

  const followUp = render('WF1', 'WF1.5')
  assert.match(followUp, /فعالیت پیگیری/)
  assert.match(followUp, /زمان پیگیری/)
  assert.match(followUp, /SLA برای پیگیری تعریف نشده است/)
  assert.doesNotMatch(followUp, /فشار عملیاتی|مهلت نهایی|هدف زمانی|موارد تکمیل‌شدهٔ مشمول SLA/)

  const qualification = latest.workflows[2].stages[1]
  const abandoned = render('WF3', 'WF3.2')
  assert.match(abandoned, /سرنخ‌های رهاشده/)
  assert.ok(abandoned.includes(`رهاشده</dt><dd><strong>${number.format(qualification.abandoned.value)}`))
  assert.ok(abandoned.includes(`سرنخ باز</dt><dd><strong>${number.format(qualification.open.value)}`))
  assert.match(render('WF3', 'WF3.1'), /مسئول تماس اول هنوز تعیین نشده است/)
  assert.doesNotMatch(render('WF3', 'WF3.1'), /سرنخ‌های رهاشده/)
})

test('evidence preserves independent evaluated severities, data quality and valid zero', () => {
  const synthetic = fixture.scenarios['display-states']
  const picking = render('WF1', 'WF1.2', synthetic)
  assert.match(picking, /class="workflow-evidence__status" data-severity="critical"><i/)
  assert.match(picking, /class="workflow-evidence__status" data-severity="warning"><i/)
  const unclassified = render('WF1', 'WF1.4', synthetic)
  assert.doesNotMatch(unclassified, /class="workflow-evidence__status"/)

  const earliest = fixture.snapshots[0]
  assert.match(render('WF1', 'WF1.2', earliest), /دارای دیرکرد<\/dt><dd><strong>۰<\/strong>/)
  assert.match(render('WF2', 'WF2.2', earliest), /داده ناقص است/)
  const states = synthetic.workflows.flatMap(({ id, stages }) => stages.map((stage) => render(id, stage.id, synthetic))).join('')
  assert.match(states, /داده در دسترس نیست/)
  assert.match(states, /داده به‌روز نیست/)
  assert.match(states, /مورد واجد شرایطی وجود ندارد/)
  assert.match(states, /این مرحله برای مشاهدهٔ انتخاب‌شده کاربرد ندارد/)
  assert.equal(render('WF1', 'WF1.2', null), '', 'cleared reads must not retain previous evidence')
})

test('the observation date selects an exact authorized revision and preserves the chosen stage', () => {
  const later = latest.snapshot
  const other = fixture.snapshots.find(({ snapshot }) => snapshot.observationDate !== later.observationDate)
  const olderRevision = { ...later, id: 'older-revision' }
  const authorized = [later, olderRevision, other.snapshot]
  assert.deepEqual(requestForObservationDate(authorized, later.observationDate),
    { observationDate: later.observationDate, snapshotId: later.id })
  assert.deepEqual(requestForObservationDate(authorized, other.snapshot.observationDate),
    { observationDate: other.snapshot.observationDate, snapshotId: other.snapshot.id })
  assert.equal(requestForObservationDate(authorized, '2020-01-01'), null)
  assert.equal(selectedStage(latest.workflows[0]).id, 'WF1.2')
  const selected = selectedStage(latest.workflows[0], 'WF1.4')
  const historical = selectedStage(other.workflows[0], selected.id)
  assert.equal(historical.id, selected.id)
  assert.equal(historical.completionDate, other.snapshot.observationDate)
  assert.equal(historical.backlogAsOfDate, other.snapshot.observationDate)
  assert.notEqual(historical.completionDate, selected.completionDate)
  assert.equal(selectedStage(latest.workflows[1], selected.id).id, 'WF2.1')
})

test('horizontal tab navigation follows RTL order and wraps for each workflow', () => {
  for (const stages of Object.values(workflowStageIds)) {
    const count = stages.length
    assert.equal(stageTabIndex('ArrowLeft', 0, count), 1)
    assert.equal(stageTabIndex('ArrowLeft', count - 1, count), 0)
    assert.equal(stageTabIndex('ArrowRight', 0, count), count - 1)
    assert.equal(stageTabIndex('ArrowRight', 1, count), 0)
    assert.equal(stageTabIndex('Home', 1, count), 0)
    assert.equal(stageTabIndex('End', 1, count), count - 1)
    assert.equal(stageTabIndex('Tab', 0, count), null)
  }
})
