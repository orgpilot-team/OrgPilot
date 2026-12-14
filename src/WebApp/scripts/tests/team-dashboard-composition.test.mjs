import assert from 'node:assert/strict'
import { after, before, test } from 'node:test'
import { init, use } from 'echarts/core'
import { SVGRenderer } from 'echarts/renderers'
import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { MemoryRouter } from 'react-router'
import { createServer } from 'vite'
import reference from '../../src/features/dashboard/fixtures/scoped-reference-data.json' with { type: 'json' }
import workloadFixture from '../../src/features/dashboard/fixtures/team-workload-reference-data.json' with { type: 'json' }
import { fetchScopedDashboardRoot } from '../../src/features/dashboard/analytics/scoped-dashboard-api.ts'
import { amount } from '../../src/features/dashboard/analytics/dashboard-format.ts'
import { mockEndpoint, rootRequest } from './dashboard-root-test-support.mjs'

let server
let DashboardPage
let TeamDashboardContent
let createTeamWorkloadOption
let chartThemes
let PresentationProvider
let DidrahThemeProvider

before(async () => {
  server = await createServer({
    configFile: false,
    appType: 'custom',
    server: { middlewareMode: true, ws: false, watch: null },
    optimizeDeps: { noDiscovery: true },
    define: { 'import.meta.env.VITE_DIDRAH_MOCK_ANALYTICS': JSON.stringify('false') },
  })
  const [route, team, presentation, theme, workload, chartTheme] = await Promise.all([
    server.ssrLoadModule('/src/features/dashboard/DashboardPage.tsx'),
    server.ssrLoadModule('/src/features/dashboard/team/TeamDashboard.tsx'),
    server.ssrLoadModule('/src/shared/session/PresentationContext.tsx'),
    server.ssrLoadModule('/src/shared/design-system/theme/DidrahThemeProvider.tsx'),
    server.ssrLoadModule('/src/features/dashboard/team/TeamWorkload.tsx'),
    server.ssrLoadModule('/src/shared/visualization/charts/chart-theme.ts'),
  ])
  DashboardPage = route.DashboardPage
  TeamDashboardContent = team.TeamDashboardContent
  PresentationProvider = presentation.PresentationProvider
  DidrahThemeProvider = theme.DidrahThemeProvider
  createTeamWorkloadOption = workload.createTeamWorkloadOption
  chartThemes = chartTheme.chartThemes
  use(SVGRenderer)
})

after(async () => { await server?.close() })

function render(element) {
  return renderToStaticMarkup(createElement(DidrahThemeProvider, null, element))
}

function account(scopeId) {
  return {
    managerId: 'test-supervisor', canManageAccounts: false, antiforgeryToken: 'test-token', pageAccess: 'authorized',
    capabilities: ['dashboard'], dashboard: {
      role: 'teamSupervisor', managedScopeType: 'team', scopeId, visibleScopes: [{ id: scopeId, parentId: null }],
      organizationVersion: 'org-v1', policyVersion: 'policy-v1', snapshotId: 'account-projection',
    },
  }
}

function renderTeam(root) {
  const available = root.kind === 'available' ? root : undefined
  const read = {
    kind: root.kind, root: available, scope: available ? { name: available.scope.name, dates: available.referenceDates } : null,
    date: available?.snapshot.referenceDate, canRead: true, refresh() {}, selectDate() {},
  }
  const value = { managedScopeType: 'team', pageAccess: 'authorized', capabilities: ['dashboard'],
    dashboardAccessKey: null, dashboardScopeId: null, readSuspended: false }
  return render(createElement(PresentationProvider, { value }, createElement(TeamDashboardContent, { read })))
}

test('the Dashboard route selects Team, Unit or Senior from the trusted presentation context', () => {
  for (const [managedScopeType, dashboardClass] of [
    ['team', 'team-dashboard'], ['unit', 'unit-dashboard'], ['organization', 'senior-dashboard'],
  ]) {
    const value = {
      managedScopeType, pageAccess: 'authorized', capabilities: ['dashboard'],
      dashboardAccessKey: 'test-session', dashboardScopeId: 'session-scope',
    }
    const page = createElement(PresentationProvider, { value }, createElement(DashboardPage))
    const html = render(createElement(MemoryRouter, { initialEntries: ['/dashboard'] }, page))
    assert.match(html, new RegExp('class="[^"]*\\b' + dashboardClass + '\\b[^"]*"'))
    if (managedScopeType === 'team') {
      assert.match(html, /داده‌های داشبورد هنوز در دسترس نیست/)
      assert.doesNotMatch(html, /دادهٔ آزمایشی توسعه|didrah-kpi-card|نمودار|کاوش واحدهای سازمانی/)
    } else {
      assert.doesNotMatch(html, /team-dashboard-workload-heading/)
    }
  }
})

test('each Team composition renders its own snapshot cards and one selector per direct KPI', async (t) => {
  const teams = reference.organization.filter(({ acceptsChildren }) => !acceptsChildren)
  assert.equal(teams.length, 7)
  const endpoint = mockEndpoint(t, null)
  const signal = new AbortController().signal
  for (const { id, name } of teams) {
    const session = account(id)
    endpoint.setSession(session)
    const root = await fetchScopedDashboardRoot(signal, rootRequest(session))
    assert.equal(root.kind, 'available')
    root.data.children.push({ id: 'outside-team', name: 'outside-team' })
    const html = renderTeam(root)

    assert.ok(html.includes(name))
    assert.match(html, /دادهٔ آزمایشی توسعه/)
    assert.ok(html.includes(`datetime="${root.snapshot.referenceDate}"`) ||
      html.includes(`dateTime="${root.snapshot.referenceDate}"`))
    assert.match(html, /عملکرد تیم/)
    assert.match(html, /تحلیل روند شاخص‌ها/)
    assert.match(html, /مقایسهٔ دورهٔ قبل/)
    assert.match(html, /جدول داده‌های روند/)
    assert.doesNotMatch(html, /outside-team|کاوش واحدهای سازمانی|حجم کار تیم/)

    const cards = html.match(/<article class="didrah-kpi-card"[\s\S]*?<\/article>/g) ?? []
    assert.equal(cards.length, root.data.metrics.length, id)
    assert.equal((html.match(/role="radiogroup"/g) ?? []).length, 1)
    assert.equal((html.match(/type="radio"/g) ?? []).length, root.data.metrics.length, id)
    for (const [index, metric] of root.data.metrics.entries()) {
      assert.ok(cards[index].includes(metric.name))
      assert.ok(cards[index].includes(metric.unit))
      assert.ok(cards[index].includes(amount(metric.reference.value)))
    }
  }
})

test('the Team header shows missing-source and correction notices for the selected snapshot', async (t) => {
  const session = account('T_RSP')
  mockEndpoint(t, session)
  const date = '2026-09-26'
  const signal = new AbortController().signal
  const before = renderTeam(await fetchScopedDashboardRoot(signal, rootRequest(session, date, true)))
  const after = renderTeam(await fetchScopedDashboardRoot(signal, rootRequest(session, date)))
  assert.match(before, /دادهٔ منبع برای/)
  assert.match(before, /ثبت نشده/)
  assert.doesNotMatch(before, /داده‌های تاریخ مرجع اصلاح شده‌اند/)
  assert.match(after, /داده‌های تاریخ مرجع اصلاح شده‌اند/)
  assert.match(after, /تاریخ دریافت داده‌های دیررس/)
  assert.match(after, /دادهٔ اصلاح‌شده/)
  assert.match(after, /۰٫۰/)
  assert.doesNotMatch(after, /دادهٔ منبع برای/)
})

test('Team loading, access loss and snapshot conflict show the applicable status', () => {
  const loading = renderTeam({ kind: 'loading' })
  assert.match(loading, /role="status"/)
  assert.match(loading, /در حال بارگیری/)
  assert.doesNotMatch(loading, /عملکرد تیم|تحلیل روند شاخص‌ها/)

  for (const [kind, label] of [
    ['forbidden', /دسترسی به داده‌های داشبورد مجاز نیست/],
    ['unauthenticated', /نشست پایان یافته است/],
  ]) {
    const denied = renderTeam({ kind })
    assert.match(denied, label)
    assert.doesNotMatch(denied, /تلاش دوباره|تاریخ مرجع|didrah-kpi-card|تحلیل روند شاخص‌ها/)
  }

  const conflict = renderTeam({ kind: 'conflict' })
  assert.match(conflict, /نسخهٔ داده‌ها تغییر کرده است/)
  assert.match(conflict, /تلاش دوباره/)
  assert.doesNotMatch(conflict, /didrah-kpi-card|تحلیل روند شاخص‌ها/)
})

function workloadAccount(scopeId) {
  const session = account(scopeId)
  return {
    ...session,
    managerId: workloadFixture.supervisors[scopeId],
    dashboard: {
      ...session.dashboard,
      organizationVersion: workloadFixture.organizationVersions[0],
      policyVersion: 'manager-read-projections-v1',
    },
  }
}

function workloadSection(html) {
  const section = html.match(/<section dir="rtl" aria-labelledby="team-dashboard-workload-heading">[\s\S]*?<\/section>/)
  assert.ok(section, 'Expected a named RTL workload section')
  assert.match(section[0], /<h2 id="team-dashboard-workload-heading">اعضای تیم و توزیع بار کاری<\/h2>/)
  return section[0]
}

function tableRows(section) {
  assert.match(section, /<details[^>]*><summary>جدول توزیع بار کاری<\/summary><table><caption>کارهای باز اعضای تیم<\/caption>/)
  assert.match(section, /<th scope="col">شناسهٔ عضو<\/th><th scope="col">تعداد کارهای باز<\/th>/)
  return Array.from(section.matchAll(/<th scope="row"><bdi dir="ltr">([^<]+)<\/bdi><\/th><td>([^<]+)<\/td>/g),
    ([, member, tasks]) => [member, tasks])
}

test('the workload sections of all seven Team Dashboards use their authorized root rows', async (t) => {
  const endpoint = mockEndpoint(t, null)
  const signal = new AbortController().signal
  const format = new Intl.NumberFormat('fa-IR').format
  for (const scopeId of Object.keys(workloadFixture.supervisors)) {
    const session = workloadAccount(scopeId)
    endpoint.setSession(session)
    const root = await fetchScopedDashboardRoot(signal, rootRequest(session))
    assert.equal(root.kind, 'available', scopeId)
    const html = renderTeam(root)
    const section = workloadSection(html)
    const trendHeading = html.indexOf('تحلیل روند شاخص‌ها')
    assert.ok(trendHeading >= 0 && html.indexOf(section) > trendHeading)
    assert.doesNotMatch(section, /<button|<select|didrah-chart-canvas/)
    const rows = tableRows(section)
    assert.deepEqual(rows, root.workload.rows.map(({ member_id, open_tasks }) => [member_id, format(open_tasks)]), scopeId)
    if (scopeId === 'T_DIG') assert.deepEqual(rows, [['E05', '۲'], ['E06', '۳'], ['E07', '۱۴']])
  }
})

test('the workload table follows both Warehouse revisions of the same reference date', async (t) => {
  const warehouse = workloadAccount('T_WH')
  mockEndpoint(t, warehouse)
  const signal = new AbortController().signal
  const date = '2026-09-26'
  const before = await fetchScopedDashboardRoot(signal, rootRequest(warehouse, date, true))
  const restated = await fetchScopedDashboardRoot(signal, rootRequest(warehouse, date))
  assert.equal(before.snapshot.referenceDate, date)
  assert.equal(restated.snapshot.referenceDate, date)
  assert.notEqual(before.snapshot.snapshotId, restated.snapshot.snapshotId)
  assert.deepEqual(tableRows(workloadSection(renderTeam(before))),
    [['E08', '۳'], ['E09', '۰'], ['E10', '۱'], ['E11', '۴'], ['E12', '۱']])
  assert.deepEqual(tableRows(workloadSection(renderTeam(restated))),
    [['E08', '۳'], ['E09', '۱'], ['E10', '۲'], ['E11', '۰'], ['E12', '۱']])
  const chart = createTeamWorkloadOption(restated.workload.rows, 'light')
  assert.deepEqual(chart.yAxis.data, ['E08', 'E09', 'E10', 'E11', 'E12'])
  assert.deepEqual(chart.series[0].data.map(({ value }) => value), [3, 1, 2, 0, 1])
})

test('unavailable, empty, loading and denied workloads render distinct states without member rows', async (t) => {
  const marketing = workloadAccount('T_DIG')
  mockEndpoint(t, marketing)
  const root = await fetchScopedDashboardRoot(new AbortController().signal, rootRequest(marketing))
  for (const [result, label] of [
    [{ kind: 'loading' }, /در حال بارگیری داده‌های بار کاری/],
    [{ kind: 'forbidden' }, /داده‌های بار کاری در دسترس نیست/],
    [{ ...root, workload: undefined }, /داده‌های بار کاری در دسترس نیست/],
    [{ ...root, workload: { kind: 'unavailable' } }, /داده‌های بار کاری در دسترس نیست/],
    [{ ...root, workload: { kind: 'available', rows: [] } }, /عضوی برای نمایش در این تاریخ مرجع وجود ندارد/],
  ]) {
    const section = workloadSection(renderTeam(result))
    assert.match(section, label)
    assert.doesNotMatch(section, /<table|team-workload-plot|E05|E06|E07/)
  }
})

test('the workload chart maps exact ordered counts to static RTL bars in both themes', () => {
  const rows = Object.freeze([
    Object.freeze({ member_id: 'E05', open_tasks: 2 }),
    Object.freeze({ member_id: 'E06', open_tasks: 3 }),
    Object.freeze({ member_id: 'E07', open_tasks: 14 }),
  ])
  for (const theme of ['light', 'dark']) {
    const option = createTeamWorkloadOption(rows, theme)
    const [series] = option.series
    assert.equal(option.animation, false)
    assert.equal(option.series.length, 1)
    assert.equal(series.type, 'bar')
    assert.equal(series.markLine, undefined)
    assert.equal(series.itemStyle.color, chartThemes[theme].primary)
    assert.deepEqual(series.data, [{ name: 'E05', value: 2 }, { name: 'E06', value: 3 }, { name: 'E07', value: 14 }])

    const chart = init(null, chartThemes[theme].theme, { renderer: 'svg', ssr: true, width: 640, height: 160 })
    try {
      chart.setOption(option)
      const x = [0, 2, 3, 14].map((value) => chart.convertToPixel({ xAxisIndex: 0 }, value))
      const y = rows.map(({ member_id }) => chart.convertToPixel({ yAxisIndex: 0 }, member_id))
      assert.ok(x[0] > x[1] && x[1] > x[2] && x[2] > x[3], 'Bars extend from right to left')
      assert.ok(y[0] < y[1] && y[1] < y[2], 'Rows keep member order from top to bottom')
      const svg = chart.renderToSVGString()
      for (const value of ['۲', '۳', '۱۴']) assert.match(svg, new RegExp(`>${value}</text>`))
    } finally {
      chart.dispose()
    }
  }
})

test('an all-zero workload still renders the count of every member on the chart', () => {
  const rows = [{ member_id: 'E08', open_tasks: 0 }, { member_id: 'E09', open_tasks: 0 }]
  const option = createTeamWorkloadOption(rows, 'light')
  // Hide the scale labels so the check counts only the labels on the bars.
  option.xAxis.axisLabel.show = false
  const chart = init(null, chartThemes.light.theme, { renderer: 'svg', ssr: true, width: 640, height: 128 })
  try {
    chart.setOption(option)
    assert.equal((chart.renderToSVGString().match(/>۰<\/text>/g) ?? []).length, 2)
    assert.deepEqual(option.series[0].data.map(({ value }) => value), [0, 0])
  } finally {
    chart.dispose()
  }
})
