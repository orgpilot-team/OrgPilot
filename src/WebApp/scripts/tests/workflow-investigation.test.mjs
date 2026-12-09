import assert from 'node:assert/strict'
import { before, test } from 'node:test'
import { fileURLToPath } from 'node:url'
import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { build } from 'vite'
import fixture from '../../src/features/workflow-control/fixtures/workflow-reference-data.json' with { type: 'json' }
import supportingFixture from '../../src/features/workflow-control/fixtures/workflow-supporting-records.json' with { type: 'json' }
import { advertiseRecordSelections, readSupportingFixture } from '../../src/features/workflow-control/fixtures/mock-workflow-records.ts'
import { workflowStageIds } from '../../src/features/workflow-control/workflow-control-model.ts'
import { requestForObservationDate, selectedStage, stageTabIndex } from '../../src/features/workflow-control/workflow-investigation-selection.ts'

const latest = fixture.snapshots.at(-1)
const day70 = fixture.snapshots.find(({ snapshot }) => snapshot.observationDate === '2026-09-30')
const noop = () => {}
let WorkflowInvestigation
let WorkflowAnalyticalRows
let DidrahThemeProvider
let stageAnalytics
let ratioGroups

before(async () => {
  const nodeEnv = process.env.NODE_ENV
  let output
  try {
    output = await build({
      root: fileURLToPath(new URL('../../', import.meta.url)),
      configFile: false,
      logLevel: 'silent',
      plugins: [{
        name: 'workflow-investigation-test-entry',
        resolveId: (id) => id === 'virtual:workflow-investigation-test' ? '\0workflow-investigation-test' : undefined,
        load: (id) => id === '\0workflow-investigation-test' ? [
          'export { default as WorkflowInvestigation } from "/src/features/workflow-control/WorkflowInvestigation.tsx"',
          'export { WorkflowAnalyticalRows } from "/src/features/workflow-control/WorkflowAnalyticalRows.tsx"',
          'export { ratioGroups, stageAnalytics } from "/src/features/workflow-control/workflow-stage-analytics.ts"',
          'export { DidrahThemeProvider } from "/src/shared/design-system/theme/DidrahThemeProvider.tsx"',
        ].join('\n') : undefined,
      }],
      build: {
        ssr: true,
        write: false,
        rollupOptions: {
          input: 'virtual:workflow-investigation-test',
          output: { codeSplitting: false, paths: (id) => import.meta.resolve(id) },
        },
      },
    })
  } finally {
    // Use the same React runtime for rendering and for the compiled component.
    if (nodeEnv === undefined) delete process.env.NODE_ENV
    else process.env.NODE_ENV = nodeEnv
  }
  const entry = output.output.find((item) => item.type === 'chunk' && item.isEntry)
  const url = `data:text/javascript;base64,${Buffer.from(entry.code).toString('base64')}`
  const modules = await import(url)
  WorkflowInvestigation = modules.WorkflowInvestigation
  WorkflowAnalyticalRows = modules.WorkflowAnalyticalRows
  DidrahThemeProvider = modules.DidrahThemeProvider
  stageAnalytics = modules.stageAnalytics
  ratioGroups = modules.ratioGroups
})

function stageFor(snapshot, workflowId, stageId) {
  return snapshot.workflows.find(({ id }) => id === workflowId).stages.find(({ id }) => id === stageId)
}

function renderWithTheme(component, props) {
  return renderToStaticMarkup(createElement(DidrahThemeProvider, null, createElement(component, props)))
}

function render(workflowId, stageId, snapshot = latest) {
  return renderWithTheme(WorkflowInvestigation, { snapshot, workflowId, stageId, onSelectWorkflow: noop, onSelectStage: noop })
}

function renderSupplement(workflowId, stageId, snapshot = latest) {
  return renderWithTheme(WorkflowAnalyticalRows, {
    snapshot, workflowId, stage: stageFor(snapshot, workflowId, stageId), section: 'supplementary',
  })
}

function rowFor(html, title) {
  const row = [...html.matchAll(/<article\b[^>]*>.*?<\/article>/g)]
    .map(([article]) => article).find((article) => article.includes(`>${title}</h4>`))
  assert.ok(row, title)
  return row
}

function stageCard(html, stageId) {
  const card = [...html.matchAll(/<button\b[^>]*role="tab"[^>]*>.*?<\/button>/g)]
    .map(([button]) => button).find((button) => button.includes(`-tab-${stageId}"`))
  assert.ok(card, stageId)
  return card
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
  assert.match(render('WF2', 'WF2.1'), /حل مستقیم پس از پاسخ اول، بدون بازرسی انبار/)
  assert.doesNotMatch(render('WF3', 'WF3.2'), /حل مستقیم پس از پاسخ اول/)
  for (const [workflowId, stages] of Object.entries(workflowStageIds)) {
    const arrows = [...render(workflowId, stages[0]).matchAll(/<svg class="workflow-stage__arrow"[^>]+data-optional="(true|false)"[^>]*>(.*?)<\/svg>/g)]
    assert.equal(arrows.length, stages.length - 1, workflowId)
    for (const [index, [, optional, paths]] of arrows.entries()) {
      assert.equal(optional, String(stages[index + 1] === 'WF1.5'))
      assert.equal(paths, '<path d="M18 6H4"></path><path d="m8 2-4 4 4 4"></path>')
    }
  }
})

test('WF1 preserves payment cohorts, the promised deadline and the optional follow-up populations', () => {
  const payment = render('WF1', 'WF1.1', day70)
  const paymentFailure = rowFor(payment, 'نرخ پرداخت ناموفق')
  assert.match(paymentFailure, /شاخص رسمی.*۱۴.*۴۱۱/)
  assert.match(paymentFailure, /وضعیت:<\/span><strong data-severity="normal">عادی/)
  assert.match(rowFor(payment, 'رعایت تعهد زمانی مرحله'), /سنجهٔ تکمیلی مرحله.*۳۹۷.*۱۰۰٪/)
  const channels = rowFor(renderSupplement('WF1', 'WF1.1', day70), 'نرخ پرداخت ناموفق به تفکیک کانال')
  assert.match(channels, /۴٫۲۷٪.*۲۳۴.*۲٫۲۶٪.*۱۷۷/)
  assert.match(renderSupplement('WF1', 'WF1.1', day70), /ادامهٔ پرداخت تأییدنشده/)
  const promised = renderSupplement('WF1', 'WF1.4')
  const cities = rowFor(promised, 'تحویل به‌موقع به تفکیک شهر')
  assert.match(cities, /مشهد.*۴۷٫۳٪/)
  assert.match(cities, /<dt>مشهد<\/dt><dd>.*?data-severity="critical"/)
  assert.match(promised, /طبق وعدهٔ همان سفارش/)
  assert.match(rowFor(render('WF1', 'WF1.4'), 'میانهٔ زمان تحویل به ارسال تا تحویل به مشتری'), /هدف<\/dt><dd><bdi>۲۴ ساعت/)
  assert.match(rowFor(promised, 'در مسیر بدون وعدهٔ تحویل'), /برش مشاهده/)
  assert.match(rowFor(promised, 'تحویل‌شده بدون وعدهٔ تحویل'), /روز مشاهده/)

  const followUp = render('WF1', 'WF1.5')
  assert.match(followUp, /تیکت‌های معتبر پیگیری پس از تحویل/)
  assert.match(followUp, /میانهٔ زمان تحویل تا ثبت تماس پیگیری/)
  assert.doesNotMatch(followUp, /مهلت تکمیل|رعایت تعهد زمانی مرحله|کار فعال/)
  assert.match(renderSupplement('WF1', 'WF1.5'), /شاخص‌های رسمی زمینه‌ای/)
  const day70FollowUp = renderSupplement('WF1', 'WF1.5', day70)
  assert.match(rowFor(day70FollowUp, 'تیکت‌های جدید به تفکیک دسته — سؤال عمومی'), /خط مبنا<\/dt><dd><bdi>۵۴٫۵/)
})

test('WF1.2 keeps the 22:00 backlog and the stage closing balance independent on day 70', () => {
  const primary = render('WF1', 'WF1.2', day70)
  const median = rowFor(primary, 'میانه زمان جمع‌آوری (پرداخت تا جمع‌آوری)')
  assert.match(median, /۱۶ ساعت و ۵۰ دقیقه/)
  assert.match(median, /data-severity="critical"/)
  assert.doesNotMatch(median, /didrah-metric-deviation|وضعیت شاخص رسمی/)
  const sla = rowFor(primary, 'سفارش‌های جمع‌آوری‌شده ظرف ۱۲ ساعت')
  assert.match(sla, /۱۸۵.*۳۳۳.*۵۱۸.*۳۵٫۷٪/)
  assert.match(sla, /data-severity="critical"/)
  const backlog = rowFor(primary, 'سفارش‌های پرداخت‌شده جمع‌آوری‌نشده (ساعت ۲۲)')
  assert.match(backlog, /datetime="2026-09-30T22:00:00\+03:30"/i)
  assert.match(backlog, /۱۴۸/)
  assert.match(rowFor(primary, 'کار معوق'), /dateTime="2026-10-01T00:00:00\+03:30".*<bdi>۰<\/bdi>/)
  const supplement = renderSupplement('WF1', 'WF1.2', day70)
  const balance = rowFor(supplement, 'تغییر حجم کار فعال')
  assert.match(balance, /۳۲۰.*\+۳۹۷.*−۵۱۸.*−۱۱.*۱۸۸/)
  assert.match(rowFor(supplement, 'میانهٔ زمان پرداخت موفق تا جمع‌آوری'), /وضعیت:<\/span><strong data-severity="warning">هشدار/)
  assert.doesNotMatch(supplement, /میانه زمان جمع‌آوری \(واحد عملیات\)/)
})

test('WF2 separates the complaint stage, warehouse inspection and whole-complaint evaluations', () => {
  const firstResponse = render('WF2', 'WF2.1', day70)
  assert.match(rowFor(firstResponse, 'رعایت تعهد زمانی مرحله'), /۰.*۲۸.*۰٪/)
  assert.doesNotMatch(firstResponse, /در جمعیت تیم پاسخ‌گویی/)
  assert.match(rowFor(renderSupplement('WF2', 'WF2.1', day70), 'میانه زمان پاسخ اول (تیم پاسخ‌گویی)'), /در جمعیت تیم پاسخ‌گویی/)
  const inspection = renderSupplement('WF2', 'WF2.2', day70)
  assert.match(rowFor(inspection, 'میانه زمان بازرسی مرجوعی/معیوب در انبار'), /جمعیت گسترده‌تر/)
  assert.match(rowFor(render('WF2', 'WF2.2', day70), 'شکایت‌های تأییدشده در انتظار بازرسی'), /داده در دسترس نیست/)
  assert.match(rowFor(inspection, 'مسیر نامعلوم در برش مشاهده'), /<bdi>۲۰<\/bdi>/)
  assert.match(rowFor(inspection, 'عبور مشاهده‌شده بدون بازرسی'), /روز مشاهده/)

  const resolution = renderSupplement('WF2', 'WF2.3', latest)
  const primary = render('WF2', 'WF2.3', latest)
  assert.match(rowFor(resolution, 'بازگشایی مشاهده‌شده'), /<bdi>۲<\/bdi>/)
  assert.match(rowFor(primary, 'میانهٔ زمان بازرسی تا حل معتبر همان نوبت'), /فاصلهٔ بازرسی تا حل معتبر همان نوبت/)
  assert.match(rowFor(primary, 'رعایت تعهد زمانی مرحله'), /مهلت تکمیل.*۲۴ ساعت.*۱۵.*۱۰۰٪/)
  assert.match(rowFor(primary, 'شکایت‌های فعال پس از بازرسی'), /<bdi>۱۱<\/bdi>.*داده ناقص است/)
  assert.match(rowFor(primary, 'کار معوق'), /didrah-metric-unavailable">داده ناقص است/)
  assert.match(rowFor(resolution, 'میانه زمان حل شکایت/مرجوعی'), /ثبت شکایت تا حل آن/)
  assert.match(rowFor(resolution, 'بازگشایی در انتظار نتیجهٔ معلوم'), /برش مشاهده/)
})

test('WF3 preserves acquisition, mature contact, abandonment and proposal populations', () => {
  assert.match(render('WF3', 'WF3.1'), /مسئول تماس اول هنوز تعیین نشده است/)
  const firstContact = renderSupplement('WF3', 'WF3.1', latest)
  assert.match(rowFor(firstContact, 'تماس در ۲۴ ساعت برای گروه ثبت'),
    /dateTime="2026-10-19".*۱۶.*۲۱/)
  assert.match(rowFor(firstContact, 'هزینه هر سرنخ (۷ روز اخیر)'),
    /dateTime="2026-10-14".*dateTime="2026-10-20".*۱٬۳۲۰/)
  const qualification = renderSupplement('WF3', 'WF3.2', latest)
  assert.match(rowFor(qualification, 'رهاشده در برش'), /۱۴ روز بدون پیشرفت.*۱٬۶۱۲/)
  assert.match(rowFor(qualification, 'تغییر حجم کار فعال'), /۱۶۵/)
  assert.match(rowFor(render('WF3', 'WF3.2', latest), 'کار معوق'), /۱۱۳/)
  assert.match(rowFor(qualification, 'خروج بر اثر رهاشدن'), /<bdi>۱۴<\/bdi>/)

  const proposal = render('WF3', 'WF3.3', latest)
  assert.match(rowFor(proposal, 'رعایت تعهد زمانی مرحله'), /dateTime="2026-10-20".*۹.*۲.*۱۱/)
  assert.match(renderSupplement('WF3', 'WF3.3', latest), /dateTime="2026-10-14".*dateTime="2026-10-20"/)
  const close = render('WF3', 'WF3.4', latest)
  const pipeline = rowFor(close, 'فرصت‌های باز (پیشنهاد ارسال‌شده و بسته‌نشده)')
  assert.match(pipeline, /dateTime="2026-10-21T00:00:00\+03:30".*۱۲۸.*خط مبنا.*۱۵۰/)
  assert.match(rowFor(close, 'نرخ برد فرصت‌ها (۳۰ روز اخیر)'), /dateTime="2026-09-21".*۷۵.*۳۱۹.*۲۳٫۵٪/)
  assert.match(rowFor(renderSupplement('WF3', 'WF3.4'), 'نتیجهٔ فرصت‌های بسته‌شده'), /برد.*۳.*باخت.*۹.*۱۲/)
})

test('the MVP analytical rows omit record buttons even when record selections are authorized', () => {
  const populations = readSupportingFixture(supportingFixture, fixture.snapshots)
  assert.ok(populations)
  assert.equal(populations.length, 4)
  for (const { selection } of populations) {
    const { snapshotId, workflowId, stageId } = selection
    const aggregate = fixture.snapshots.find(({ snapshot }) => snapshot.id === snapshotId)
    const pin = advertiseRecordSelections(aggregate, populations)
    const stage = stageFor(pin, workflowId, stageId)
    const renderBoth = (snapshot) => render(workflowId, stageId, snapshot) + renderSupplement(workflowId, stageId, snapshot)
    const records = ['primary', 'supplementary'].flatMap((section) =>
      stageAnalytics(pin, workflowId, stage, section).metrics.flatMap((metric) => metric.records))
    assert.deepEqual(records, [selection])
    for (const snapshot of [aggregate, pin]) {
      const rows = [...renderBoth(snapshot).matchAll(/<article\b[^>]*>.*?<\/article>/g)]
      assert.ok(rows.length > 0, stageId)
      for (const [row] of rows) assert.doesNotMatch(row, /<button\b/)
    }
  }
})

test('supplementary regions start hidden and do not render chart containers or row content', () => {
  const html = render('WF1', 'WF1.5')
  const toggle = html.match(/<button[^>]*aria-expanded="false"[^>]*aria-controls="([^"]+)"[^>]*>/)
  assert.ok(toggle)
  assert.ok(html.includes(`id="${toggle[1]}" hidden=""></div>`))
  assert.doesNotMatch(html, /didrah-chart-canvas|شاخص‌های رسمی زمینه‌ای/)
  assert.ok(html.includes('تیکت‌های معتبر پیگیری پس از تحویل'))
  assert.equal(render('WF1', 'WF1.2', null), '', 'cleared reads must not retain previous evidence')
})

test('evidence preserves independent evaluated severities and data quality', () => {
  const synthetic = fixture.scenarios['display-states']
  const picking = render('WF1', 'WF1.2', synthetic)
  assert.match(picking, /class="didrah-metric-status"><span>وضعیت:<\/span><strong data-severity="critical"/)
  assert.match(stageCard(picking, 'WF1.2'), /data-bottleneck="detected">گلوگاه شناسایی شد/)
  assert.match(stageCard(picking, 'WF1.2'), /aria-selected="true"[^>]*data-severity="warning"/)
  assert.match(stageCard(render('WF1', 'WF1.1', synthetic), 'WF1.2'), /aria-selected="false"[^>]*data-severity="warning"/)
  assert.doesNotMatch(stageCard(picking, 'WF1.2'), /بحرانی|هشدار/)
  assert.match(stageCard(picking, 'WF1.1'), /data-bottleneck="not-detected">گلوگاه شناسایی نشد/)
  assert.match(stageCard(picking, 'WF1.3'), /data-bottleneck="unknown">گلوگاه: نامشخص/)
  assert.match(stageCard(picking, 'WF1.5'), /data-bottleneck="not-applicable">گلوگاه: بدون کاربرد/)
  assert.match(stageCard(render('WF1', 'WF1.4'), 'WF1.4'), /data-severity="warning".*data-bottleneck="detected"/)
  const statuses = structuredClone(synthetic)
  for (const [stageId, severity] of [['WF2.1', 'critical'], ['WF2.2', 'critical'], ['WF2.3', 'normal']]) {
    stageFor(statuses, 'WF2', stageId).health.severity = severity
  }
  const complaints = render('WF2', 'WF2.1', statuses)
  const firstResponseMedian = rowFor(complaints, 'میانهٔ زمان ثبت شکایت تا پاسخ اول')
  assert.match(firstResponseMedian, /workflow-analysis__quality">ارزیابی‌نشده/)
  assert.doesNotMatch(firstResponseMedian, /didrah-metric-status|وضعیت:/)
  assert.match(stageCard(complaints, 'WF2.1'), /data-severity="critical"/)
  assert.doesNotMatch(stageCard(complaints, 'WF2.2'), /data-severity=/)
  assert.match(stageCard(complaints, 'WF2.3'), /data-severity="normal"/)
  assert.match(stageCard(render('WF3', 'WF3.1', synthetic), 'WF3.1'), /مورد واجد شرایطی وجود ندارد.*داده به‌روز نیست/)
  const states = synthetic.workflows.flatMap(({ id, stages }) => stages.map((stage) =>
    render(id, stage.id, synthetic) + renderSupplement(id, stage.id, synthetic))).join('')
  assert.match(states, /داده در دسترس نیست/)
  assert.match(states, /داده به‌روز نیست/)
  assert.match(states, /مورد واجد شرایطی وجود ندارد/)
  assert.match(states, /این مرحله برای مشاهدهٔ انتخاب‌شده کاربرد ندارد/)
})

test('a missing ratio stays unavailable even when its numerical population is still known', () => {
  const pin = structuredClone(day70)
  pin.results['WF1.2:sla'].reading.observation = { availability: 'partial', value: null }
  const row = rowFor(renderSupplement('WF1', 'WF1.2', pin), 'رعایت تعهد زمانی مرحله')
  assert.match(row, /۱۸۵.*۳۳۳.*۵۱۸/)
  assert.match(row, /class="didrah-metric-unavailable">داده ناقص است/)
  assert.doesNotMatch(row, /نسبت واقعی|۳۵٫۷/)
  assert.match(stageCard(render('WF1', 'WF1.2', pin), 'WF1.2'), /SLA: داده ناقص است/)
})

test('all stage sections preserve approved priority, source results and contextual KPI families across historical pins', () => {
  const expected = {
    'WF1.1': [['WF1.1:elapsed-median', 'WF1.1:sla', 'K_SAL_PAYFAIL'], ['K_ORG_ORDERS', 'K_SAL_CONV', 'K_WF1_SLA']],
    'WF1.2': [['K_WH_PICK_MED', 'K_WH_PICK_12H_PCT', 'K_WH_BACKLOG', 'WF1.2:closing:overdue'], ['K_WF1_SLA']],
    'WF1.3': [['K_SHP_HANDOVER_MED', 'WF1.3:sla', 'WF1.3:closing:open', 'WF1.3:closing:overdue'], ['K_SHP_ONTIME', 'K_WF1_SLA']],
    'WF1.4': [['WF1.4:elapsed-median', 'K_SHP_ONTIME', 'WF1.4:closing:open', 'WF1.4:closing:overdue'], ['K_SHP_DELIV_DAYS_MED', 'K_WF1_SLA']],
    'WF1.5': [['WF1.5:daily:completed', 'WF1.5:linked-orders:unique-orders', 'WF1.5:elapsed-median'], ['K_RSP_TICKETS_BY_CAT', 'K_RSP_FRT_MED']],
    'WF2.1': [['WF2.1:elapsed-median', 'WF2.1:sla', 'WF2.1:closing:open', 'WF2.1:closing:overdue'],
      ['K_CMP_TICKETS', 'K_CMP_BACKLOG', 'K_RSP_FRT_MED', 'K_WF2_SLA']],
    'WF2.2': [['WF2.2:elapsed-median', 'WF2.2:sla', 'WF2.2:closing:open', 'WF2.2:closing:overdue'], ['K_WH_INSPECT_MED', 'K_WF2_SLA']],
    'WF2.3': [['WF2.3:elapsed-median', 'WF2.3:sla', 'WF2.3:closing:open', 'WF2.3:closing:overdue'],
      ['K_CMP_RES_MED', 'K_CMP_RES_48H_PCT', 'K_CMP_BACKLOG', 'K_WF2_SLA']],
    'WF3.1': [['WF3.1:elapsed-median', 'K_ENT_FC_SLA', 'WF3.1:closing:open', 'WF3.1:closing:overdue'],
      ['K_DIG_LEADS', 'K_DIG_CPL_7D', 'K_WF3_SLA_7D']],
    'WF3.2': [['WF3.2:elapsed-median', 'WF3.2:sla', 'WF3.2:closing:open', 'WF3.2:closing:overdue'], ['K_ENT_FC_SLA', 'K_WF3_SLA_7D']],
    'WF3.3': [['WF3.3:elapsed-median', 'WF3.3:sla', 'WF3.3:closing:open', 'WF3.3:closing:overdue'], ['K_WF3_SLA_7D']],
    'WF3.4': [['WF3.4:elapsed-median', 'WF3.4:sla', 'K_ENT_PIPELINE', 'WF3.4:closing:overdue', 'K_ENT_WINRATE_30D'],
      ['K_ENT_CONTRACT_MTD', 'K_WF3_SLA_7D']],
  }
  const percent = new Intl.NumberFormat('fa-IR', { style: 'percent', maximumFractionDigits: 1 })
  for (const snapshot of fixture.snapshots) {
    for (const { id, stages } of snapshot.workflows) {
      for (const stage of stages) {
        const primary = stageAnalytics(snapshot, id, stage, 'primary')
        const supplementary = stageAnalytics(snapshot, id, stage, 'supplementary')
        assert.deepEqual(primary.metrics.map(({ id }) => id), expected[stage.id][0], stage.id)
        const contextual = supplementary.metrics.filter(({ relation, id }) => relation === 'contextual' && id !== 'K_OPS_PICK_MED')
        assert.deepEqual([...new Set(contextual.map(({ result }) => result.metricId))].sort(), [...expected[stage.id][1]].sort(), stage.id)
        const sections = [...primary.metrics, ...supplementary.metrics]
        for (const metric of sections) {
          assert.equal(metric.population, snapshot.populations[metric.result.populationId], metric.id)
          assert.equal(metric.definition, snapshot.definitions[metric.result.metricId], metric.id)
          assert.equal(metric.result, snapshot.results[metric.id], metric.id)
          if (primary.metrics.includes(metric)) {
            assert.equal(metric.definition.kind, metric.id.startsWith('K_') ? 'official' : 'supplementary', metric.id)
          }
        }
        const represented = new Set(sections.map(({ id }) => id))
        const { flow, partition } = supplementary
        if (flow) {
          for (const metric of [flow.opening, flow.incoming, flow.completed, flow.closing,
            ...(flow.exits.length === 1 ? flow.exits : [])]) represented.add(metric.id)
        }
        if (partition) for (const metric of [partition.total, ...partition.parts]) represented.add(metric.id)
        for (const { resultId } of stage.rows) {
          if (represented.has(resultId)) continue
          const result = snapshot.results[resultId]
          if (resultId === 'K_OPS_PICK_MED') {
            assert.deepEqual(result.reading, snapshot.results.K_WH_PICK_MED.reading)
            assert.deepEqual(result.evaluation, snapshot.results.K_WH_PICK_MED.evaluation)
            continue
          }
          assert.equal(result.reading.kind, 'count', resultId)
          assert.ok(sections.some((metric) => {
            const ratio = ratioGroups(metric)
            return metric.result.populationId === result.populationId && ratio &&
              [ratio.total, ...ratio.parts].some(({ groupId }) => groupId === result.reading.groupId)
          }), resultId)
        }
        assert.deepEqual(stage.health.evidenceRefs,
          primary.metrics.filter(({ definition }) => definition.rule.kind !== 'informational').map(({ id }) => id),
          stage.id)
        if (snapshot === day70 || snapshot === latest) {
          const html = render(id, stage.id, snapshot)
          assert.equal((html.match(/<article\b/g) ?? []).length, primary.metrics.length, stage.id)
          const card = stageCard(html, stage.id)
          const outcome = stage.bottlenecks[0].outcome
          assert.ok(card.includes(`data-bottleneck="${outcome}"`), stage.id)
          assert.ok(card.includes(`data-severity="${stage.health.severity}"`), stage.id)
          if (stage.id === 'WF1.5') {
            assert.match(card, /اختیاری · بدون SLA/)
          } else {
            const { value } = snapshot.results[`${stage.id}:sla`].reading.observation
            assert.ok(card.includes(`SLA: <bdi>${percent.format(value / 100)}</bdi>`), stage.id)
          }
        }
      }
    }
  }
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
  const period = other.populations[historical.id + ':daily'].period
  assert.equal(period.endDate, other.snapshot.observationDate)
  assert.notEqual(period.endDate, latest.populations[selected.id + ':daily'].period.endDate)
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
