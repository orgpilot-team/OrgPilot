import test from 'node:test'
import assert from 'node:assert/strict'
import { assertContractVocabulary, validateComponent, validateOperationResponse,
  validateFormalContent } from '../../src/shared/api/contract-validation.ts'
import { readAdditionalKpiPage } from '../../src/shared/api/additional-kpi-validation.ts'
import { readPresentation, readReportVersion, readQuestionStatus } from '../../src/shared/api/presentation-validation.ts'
import { readAccountSession } from '../../src/shared/session/account-session.ts'

import { readDashboardDates, readDashboardHistory, readDashboardComparison,
  readDashboardSalesTarget, readWorkflowState } from '../../src/shared/api/dashboard-validation.ts'

const expected = {
  contentType: 'report', managerId: 'M1', contentId: 'report-1',
  contentVersion: 'report-version/report-1', scopeRef: 'ORG', snapshotId: 'snapshot-1',
}
const lineage = {
  queryId: 'query-1', evidenceRef: 'evidence-1', scopeRef: expected.scopeRef,
  snapshotId: expected.snapshotId, sourceVersion: expected.contentVersion, measureRef: 'KPI',
}
const chart = {
  schemaVersion: '1.0', policyVersion: 'chart-policy-v1/' + 'a'.repeat(64), chartId: 'kpi/KPI',
  sourceKind: 'report', sourceId: expected.contentId, sourceVersion: expected.contentVersion,
  scopeRef: expected.scopeRef, snapshotId: expected.snapshotId, type: 'line',
  measureRef: 'KPI', titleFa: 'شاخص', unit: 'IRR', axis: { unit: 'IRR', displayPrecision: 3 },
  categories: [{ id: 'd1', labelFa: 'روز اول', order: 0 }, { id: 'd2', labelFa: 'روز دوم', order: 1 }],
  series: [{ id: 'KPI', labelFa: 'شاخص', unit: 'IRR', order: 0, points: [
    { categoryId: 'd1', value: null, lineage },
    { categoryId: 'd2', value: '9007199254740993.125', lineage },
  ] }], targetLine: null,
}
const content = { report_day: 10, manager_id: 'M1', items: [], numbers: [], data_issues: [], text_fa: 'گزارش' }
const envelope = {
  schemaVersion: '1.0', contentType: expected.contentType, contentId: expected.contentId,
  contentVersion: expected.contentVersion, scopeRef: expected.scopeRef, snapshotId: expected.snapshotId,
  status: 'available', content, charts: [chart], unavailableCharts: [],
}

test('all published schema keywords, references and formats are supported', () => assertContractVocabulary())
test('legacy session consumer remains valid and optional level identity is accepted', () => {
  const session = { managerId: 'M1', canManageAccounts: false, antiforgeryToken: 'test',
    pageAccess: 'authorized', capabilities: ['dashboard'], dashboard: { role: 'seniorManager',
      managedScopeType: 'organization', scopeId: 'ORG', organizationVersion: 'org-v1',
      policyVersion: 'policy-v1', snapshotId: 'snapshot-1', visibleScopes: [{ id: 'ORG', parentId: null }] } }
  assert.equal(validateOperationResponse('GetAccountSession', 200, session), true)
  assert.equal(readAccountSession(session)?.displayName, null)
  const namedSession = { ...session, displayName: ' سارا توانا ' }
  assert.equal(validateOperationResponse('GetAccountSession', 200, namedSession), true)
  assert.equal(readAccountSession(namedSession)?.displayName, 'سارا توانا')
  assert.equal(validateOperationResponse('GetAccountSession', 200, { ...session, dashboard: {
    ...session.dashboard, managedLevelId: 'organization', presentationClassification: 'root' } }), true)
  assert.equal(validateOperationResponse('GetAccountSession', 200, { ...session, capabilities: 'dashboard' }), false)
  assert.equal(validateOperationResponse('GetAccountSession', 401, undefined), true)
  assert.equal(validateOperationResponse('unknown', 200, session), false)
})
test('exact chart values and null survive; numeric or altered lineage charts are isolated', () => {
  assert.equal(validateComponent('ChartPoint', chart.series[0].points[1]), true)
  const result = readPresentation(envelope, expected)
  assert.equal(result.charts[0].series[0].points[1].value, '9007199254740993.125')
  assert.equal(result.charts[0].series[0].points[0].value, null)
  for (const mutate of [
    item => { item.series[0].points[1].value = 9007199254740992 },
    item => { item.series[0].points[1].lineage.snapshotId = 'other' },
    item => { item.type = 'renderer-specific' },
    item => { item.schemaVersion = '2.0' },
    item => { item.series[0].points.reverse() },
    item => { item.titleFa = 'x'.repeat(257) },
  ]) {
    const bad = structuredClone(chart)
    mutate(bad)
    const result = readPresentation({ ...envelope, charts: [bad] }, expected)
    assert.deepEqual(result.content, content)
    assert.equal(result.charts.length, 0)
    assert.equal(result.unavailableCharts.length, 1)
  }
})
test('invalid envelope, scope, version or formal content is rejected entirely', () => {
  for (const value of [
    { ...envelope, scopeRef: 'other' },
    { ...envelope, schemaVersion: '2.0' },
    { ...envelope, content: { ...content, manager_id: 'M2' } },
    { ...envelope, content: { ...content, numbers: 'invalid' } },
    { ...envelope, content: { ...content, unexpected: 'not declared' } },
    { ...envelope, content: { question_id: 'report-1', manager_id: 'M1', answer_status: 'answered', answer_fa: 'x' } },
  ]) assert.equal(readPresentation(value, expected), null)
  assert.equal(validateFormalContent('report', { ...content, items: Array(6).fill({}) }), false)
})
test('duplicate or excessive chart sets are withheld without dropping the report', () => {
  for (const charts of [[chart, chart], Array.from({ length: 11 }, (_, i) => ({ ...chart, chartId: 'c' + i }))]) {
    const result = readPresentation({ ...envelope, charts }, expected)
    assert.deepEqual(result.content, content)
    assert.equal(result.charts.length, 0)
    assert.equal(result.unavailableCharts.length, 1)
  }
})
test('published report metadata binds the exact authorized immutable presentation', () => {
  const version = { versionRef: expected.contentVersion, reportId: expected.contentId, reportDay: 10,
    dataThrough: '2026-11-30', scopeId: 'ORG', snapshotId: expected.snapshotId, organizationVersion: 'org-v1',
    policyVersion: 'policy-v1', versionKind: 'as_reported', predecessorRef: null, originalRef: null,
    restatementReason: null, publishedAt: '2026-12-01T08:00:00+00:00' }
  const context = { ...expected, reportDay: 10, organizationVersion: 'org-v1', policyVersion: 'policy-v1' }
  assert.equal(readReportVersion({ version, presentation: envelope }, context).presentation.charts.length, 1)
  assert.equal(readReportVersion({ version: { ...version, organizationVersion: 'old' }, presentation: envelope }, context), null)
})
test('decision worklist requires authorship and a nullable publication reference', () => {
  const id = '00000000-0000-0000-0000-000000000001'
  const decision = { id, action: null, cardVersion: null, cardHash: null, status: 'Confirmed',
    affectedScopes: null, criterion: null, deadline: null, approverId: null, feedback: null,
    isAuthor: false, canReview: false, canRevise: false, measurementStartsAt: null, tasks: [] }
  const metric = { kpiId: 'KPI', entityId: 'ORG', value: 10, comparison: 0 }
  const proposal = { sourceRef: 'block/option', action: 'Review shift coverage', requiredScopes: ['ORG'],
    deadline: '2026-12-14', criterion: { target: metric, guardrail: metric, measurementDays: 3 },
    reportId: 'report-1', reportVersionRef: null, decisionId: id }
  const response = { antiforgeryToken: 'test', worklist: { decisions: [decision], proposals: [proposal],
    visibleScopes: ['ORG'], assignableManagers: [], canPropose: true } }
  const valid = value => validateOperationResponse('GetDecisionWorklist', 200, value)
  assert.equal(valid(response), true)
  for (const [collection, field, wrongType] of [
    ['decisions', 'isAuthor', 'false'],
    ['proposals', 'reportId', null],
    ['proposals', 'reportVersionRef', 1],
    ['proposals', 'decisionId', 'not-a-uuid'],
  ]) {
    const altered = structuredClone(response)
    altered.worklist[collection][0][field] = wrongType
    assert.equal(valid(altered), false, field)
    delete altered.worklist[collection][0][field]
    assert.equal(valid(altered), false, field)
  }
})
test('question status accepts null pending content and binds accepted content to the job', () => {
  const context = { jobId: 'job-1', questionId: 'Q1', managerId: 'M1', scopeRef: 'ORG', snapshotId: 'snapshot-1' }
  const pending = { state: 'ready', resultRef: null, validationReceiptRef: null, failureCode: null, answer: null }
  assert.deepEqual(readQuestionStatus(pending, context), pending)
  assert.equal(readQuestionStatus({ ...pending, state: 'unknown' }, context), null)
  assert.equal(readQuestionStatus({ ...pending, validationReceiptRef: 'invented' }, context), null)
  assert.equal(readQuestionStatus({ ...pending, state: 'failed' }, context), null)
  assert.equal(readQuestionStatus({ ...pending, state: 'failed', failureCode: 'deadline_exceeded' }, context).state, 'failed')
  const answer = { question_id: 'Q1', manager_id: 'M1', answer_status: 'answered', answer_fa: 'پاسخ' }
  const accepted = { state: 'succeeded', resultRef: 'job-1/answer', validationReceiptRef: 'receipt',
    failureCode: null, answer, presentation: { ...envelope, contentType: 'answer', contentId: 'Q1',
      contentVersion: 'job-1/answer', content: answer, charts: [] } }
  assert.equal(readQuestionStatus(accepted, context).presentation.content.question_id, 'Q1')
  assert.equal(readQuestionStatus({ ...accepted, validationReceiptRef: null }, context), null)
  assert.equal(readQuestionStatus({ ...accepted, resultRef: 'other/answer' }, context), null)
  assert.equal(readQuestionStatus({ ...accepted, presentation: { ...accepted.presentation,
    content: { ...answer, answer_fa: 'changed' } } }, context), null)
})


test('dashboard period contract preserves exact decimal strings, coverage and unavailable values', () => {
  const snapshot = { id: 'snapshot-1', organizationVersion: 'org-v1', policyVersion: 'policy-v1' }
  const window = { from: '2026-11-29', through: '2026-11-30',
    queryId: '00000000-0000-0000-0000-000000000001', observedDays: 2, expectedDays: 2,
    value: '9007199254740993.125', sourceQueryIds: ['query-1'] }
  const comparison = { snapshot, scopeId: 'ORG', measure: 'KPI', cutoff: '2026-11-30',
    outcome: 'available', method: 'registered_population', current: window,
    previous: { ...window, from: '2026-11-27', through: '2026-11-28', value: '9007199254740993.000' },
    difference: '0.125', definitionId: 'definition-1', unit: 'count' }
  assert.equal(validateOperationResponse('GetDashboardPeriodComparison', 200, comparison), true)
  assert.equal(validateOperationResponse('GetDashboardPeriodComparison', 200,
    { ...comparison, current: { ...window, value: 9007199254740992 } }), false)
  assert.equal(validateOperationResponse('GetDashboardPeriodComparison', 200,
    { ...comparison, outcome: 'invented' }), false)
  assert.equal(validateOperationResponse('GetDashboardPeriodComparison', 200,
    { ...comparison, outcome: 'data_unavailable', difference: null, method: null,
      definitionId: null, unit: null, current: { ...window, value: null },
      previous: { ...comparison.previous, value: null } }), true)
  assert.equal(validateOperationResponse('GetDashboardPeriodComparison', 403, undefined), true)
})

test('dashboard response readers bind every page to its selected scope, snapshot and cursor', () => {
  const snapshot = { id: 'snapshot-1', organizationVersion: 'org-v1', policyVersion: 'policy-v1' }
  const expected = { snapshot, scopeId: 'ORG', cutoff: '2026-11-30', from: '2026-11-01',
    through: '2026-11-30', measure: 'KPI', dimensionType: 'channel', dimensionValue: null, limit: 2 }
  const point = { id: 'p1', scopeId: 'ORG', measure: 'KPI', period: '2026-11-30',
    dimensionType: 'channel', dimensionValue: 'a', value: '9007199254740993.125',
    sourceQueryId: 'source', definitionId: 'def', unit: 'count', precision: 3, label: 'شاخص' }
  const next = { ...point, id: 'p2', dimensionValue: 'b' }
  const response = { snapshot, scopeId: 'ORG', cutoff: expected.cutoff, from: expected.from,
    through: expected.through, queryId: '00000000-0000-0000-0000-000000000001',
    outcome: 'available', truncated: true, points: [point, next],
    nextBeforePeriod: next.period, nextAfterDimensionValue: 'b' }
  assert.deepEqual(readDashboardHistory(response, expected), response)
  assert.equal(readDashboardHistory({ ...response, queryId: '' }, expected), null)
  for (const altered of [
    { ...response, snapshot: { ...snapshot, id: 'other' } },
    { ...response, scopeId: 'T1' },
    { ...response, points: [{ ...point, measure: 'OTHER' }, next] },
    { ...response, points: [point, { ...next, value: 'NaN' }] },
    { ...response, points: [point, point] },
    { ...response, points: [next, point] },
    { ...response, nextAfterDimensionValue: 'a' },
    { ...response, truncated: false },
  ]) assert.equal(readDashboardHistory(altered, expected), null)
  const pageTwo = { ...response, points: [{ ...next, id: 'p3', dimensionValue: 'c' }],
    truncated: false, nextBeforePeriod: null, nextAfterDimensionValue: null }
  const cursor = { ...expected, beforePeriod: next.period, afterDimensionValue: 'b' }
  assert.deepEqual(readDashboardHistory(pageTwo, cursor), pageTwo)
  assert.equal(readDashboardHistory({ ...pageTwo, points: [next] }, cursor), null)
})

test('dashboard comparison validates complete equal adjacent periods and unavailable state without coercing decimals', () => {
  const snapshot = { id: 'snapshot-1', organizationVersion: 'org-v1', policyVersion: 'policy-v1' }
  const expected = { snapshot, scopeId: 'ORG', cutoff: '2026-11-30', measure: 'KPI',
    from: '2026-11-29', through: '2026-11-30' }
  const current = { from: expected.from, through: expected.through, observedDays: 2, expectedDays: 2,
    queryId: '00000000-0000-0000-0000-000000000001', sourceQueryIds: ['query'], value: '9007199254740993.125' }
  const previous = { ...current, from: '2026-11-27', through: '2026-11-28',
    queryId: '00000000-0000-0000-0000-000000000002', value: '9007199254740993.000' }
  const response = { snapshot, scopeId: 'ORG', cutoff: expected.cutoff, measure: 'KPI',
    outcome: 'available', method: 'registered_population', current, previous,
    difference: '0.125', definitionId: 'def', unit: 'count' }
  assert.deepEqual(readDashboardComparison(response, expected), response)
  for (const altered of [
    { ...response, previous: { ...previous, through: current.from } },
    { ...response, current: { ...current, observedDays: 1 } },
    { ...response, method: 'registered_rolling_7d' },
    { ...response, outcome: 'incomplete' },
  ]) assert.equal(readDashboardComparison(altered, expected), null)
  assert.ok(readDashboardComparison({ ...response, outcome: 'incomplete',
    method: null, difference: null, definitionId: null, unit: null,
    current: { ...current, observedDays: 1, value: null }, previous: { ...previous, value: null } }, expected))
})

test('historical dates, Q03 and workflow responses retain the selected fence', () => {
  const snapshot = { id: 'snapshot-1', organizationVersion: 'org-v1', policyVersion: 'policy-v1' }
  const expected = { snapshot, scopeId: 'U_SAL', cutoff: '2026-11-30', from: '2026-11-01', through: '2026-11-30' }
  const dates = { snapshot, scopeId: expected.scopeId, from: expected.from, through: expected.through,
    dates: [{ dataThrough: '2026-11-29', snapshot: { ...snapshot, id: 'historical' },
      versionKind: 'restated', restatementReason: 'late-arrival' }] }
  assert.deepEqual(readDashboardDates(dates, expected), dates)
  assert.equal(readDashboardDates({ ...dates, dates: [dates.dates[0], dates.dates[0]] }, expected), null)
  const base = { snapshot, scopeId: expected.scopeId, cutoff: expected.cutoff,
    queryId: '00000000-0000-0000-0000-000000000001', outcome: 'available' }
  const q03 = { ...base, netRevenueMillionToman: '4726.8', proportionalTargetAttainmentPct: '102.8',
    sourceQueryIds: ['query'] }
  assert.deepEqual(readDashboardSalesTarget(q03, expected), q03)
  assert.equal(readDashboardSalesTarget({ ...q03, sourceQueryIds: [] }, expected), null)
  const stage = { workflowId: 'WF1', stage: 1, period: expected.cutoff, withinSla: 3,
    slaPopulation: 4, medianHours: '1.25', backlog: 5, bottleneck: false }
  const workflow = { ...base, stages: [stage] }
  assert.deepEqual(readWorkflowState(workflow, expected), workflow)
  assert.equal(readWorkflowState({ ...workflow, stages: [{ ...stage, withinSla: 5 }] }, expected), null)
  assert.equal(readWorkflowState({ ...workflow, stages: [stage, stage] }, expected), null)
})


test('threshold preview exposes exact decimal strings and immutable version references', () => {
  const preview = { candidateId: 'candidate', kpiId: 'KPI', entityId: 'ORG', currentDefinitionId: 'base',
    definitionId: 'new', previousTarget: '20', previousWarn: '18', target: '9007199254740993.125',
    warn: '18', crit: '15', direction: 1, effectiveDay: 5, organizationVersion: 'org' }
  assert.equal(validateOperationResponse('PreviewKpiThreshold', 200, preview), true)
  assert.equal(validateOperationResponse('PreviewKpiThreshold', 200, { ...preview, target: 9007199254740992 }), false)
  assert.equal(validateOperationResponse('PreviewKpiThreshold', 200, { ...preview, target: '1e9' }), false)
  assert.equal(validateOperationResponse('ConfirmKpiThreshold', 204, undefined), true)
})


test('management preview preserves exact SQL, version, and decimal strings', () => {
  const preview = {candidateId:'candidate',kpiId:'P_SESSIONS',entityId:'ORG',definitionId:'definition',
    currentDefinitionId:null,sql:'SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date',
    name:'Sessions',unit:'count',direction:1,target:'9007199254740993.125',warn:'18',crit:'15',
    escalateAfterDays:2,precision:0,validationMode:'product-native-v1',effectiveDay:5,organizationVersion:'org'}
  assert.equal(validateOperationResponse('PreviewManagedKpi',200,preview),true)
  assert.equal(validateOperationResponse('PreviewManagedKpi',200,{...preview,crit:15}),false)
  assert.equal(validateOperationResponse('ConfirmManagedKpi',204,undefined),true)
  assert.equal(validateOperationResponse('ConfirmOrganizationRevision',204,undefined),true)
})


test('management catalog separates unavailable entries and retains disabled definitions', () => {
  const item = { kpiId:'P_SESSIONS',definitionId:'definition',entityId:'ORG',name:'Sessions',unit:'count',
    sql:'SELECT date AS d, SUM(sessions) AS value FROM web_sessions GROUP BY date',owner:'M01',
    direction:1,target:'20',warn:'18',crit:'15',escalateAfterDays:2,precision:0,
    certifiedReceiptId:null,disabled:true,status:'registered' }
  const page = {configurationVersion:'config',organizationVersion:'org',businessDay:7,mode:'active',
    items:[item],nextCursor:null}
  assert.equal(validateOperationResponse('GetManagementKpis',200,page),true)
  assert.equal(validateOperationResponse('GetManagementKpis',200,{...page,items:[{...item,target:20}]}),false)
  assert.equal(validateOperationResponse('PreviewKpiAvailability',200,{candidateId:'candidate',
    kpiId:'P_SESSIONS',entityId:'ORG',definitionId:'definition',disabled:true,effectiveDay:8,organizationVersion:'org'}),true)
  assert.equal(validateOperationResponse('ConfirmKpiAvailability',204,undefined),true)
})


test('additional KPI metadata, preview values and shared setting have closed wire types', () => {
  const preview = {snapshotId:'snapshot',scopeId:'ORG',sql:'SELECT approved aggregate',
    from:'2026-01-01',through:'2026-01-01',outcome:'available',resultHash:'hash',
    points:[{period:'2026-01-01',value:'9007199254740993.125'}]}
  assert.equal(validateOperationResponse('PreviewNativeKpiSql',200,preview),true)
  assert.equal(validateOperationResponse('PreviewNativeKpiSql',200,{...preview,points:[{...preview.points[0],value:20}]}),false)
  const setting={kpiId:'P_SESSIONS',definitionId:'definition',chartType:'bar',version:'version',baseVersion:'version'}
  assert.equal(validateOperationResponse('GetSharedKpiVisualization',200,setting),true)
  assert.equal(validateOperationResponse('GetSharedKpiVisualization',200,{...setting,chartType:'donut'}),false)
  const page={snapshot:{id:'snapshot',organizationVersion:'org',policyVersion:'policy'},scopeId:'ORG',
    from:'2026-01-01',through:'2026-01-01',nextCursor:null,items:[{
      definition:{kpiId:'P_SESSIONS',definitionId:'definition',label:'Sessions',unit:'count',precision:0,target:'20',warn:'18',crit:'15'},
      visualization:setting,outcome:'data_unavailable',queryId:'00000000-0000-0000-0000-000000000001',
      points:[],charts:[],chartUnavailableCode:'data_unavailable'}]}
  assert.equal(validateOperationResponse('GetDashboardAdditionalKpis',200,page),true)
  assert.equal(validateOperationResponse('GetDashboardAdditionalKpis',200,{...page,items:[{...page.items[0],definition:{...page.items[0].definition,target:20}}]}),false)
  assert.equal(validateOperationResponse('ConfirmSharedKpiVisualization',204,undefined),true)
})

test('additional KPI page binds exact scope, definition, observations and shared chart type', () => {
  const snapshot = {id:'snapshot', organizationVersion:'org', policyVersion:'policy'}
  const pin = {snapshot, scopeId:'ORG', cutoff:'2026-01-01', from:'2026-01-01', through:'2026-01-01', limit:5}
  const definition = {kpiId:'P_SESSIONS',definitionId:'definition',label:'Sessions',unit:'count',
    precision:3,target:null,warn:null,crit:null}
  const visualization = {kpiId:definition.kpiId,definitionId:definition.definitionId,chartType:'bar',
    version:'version',baseVersion:'version'}
  const point = {id:'point-1',scopeId:'ORG',measure:definition.kpiId,period:pin.through,dimensionType:null,
    dimensionValue:null,value:'9007199254740993.125',sourceQueryId:'query-1',definitionId:definition.definitionId,
    unit:'count',precision:3,label:'Sessions'}
  const spec = {...chart, sourceKind:'dashboard',sourceId:'additional/P_SESSIONS',sourceVersion:'version-hash',
    scopeRef:'ORG',snapshotId:snapshot.id,type:'bar',measureRef:definition.kpiId,titleFa:definition.label,unit:'count',
    axis:{unit:'count',displayPrecision:3},categories:[{id:pin.through,labelFa:pin.through,order:0}],
    series:[{id:definition.kpiId,labelFa:definition.label,unit:'count',order:0,points:[{categoryId:pin.through,
      value:point.value,lineage:{queryId:point.sourceQueryId,evidenceRef:point.id,scopeRef:'ORG',
        snapshotId:snapshot.id,sourceVersion:'version-hash',measureRef:definition.kpiId}}]}]}
  const item = {definition,visualization,outcome:'available',queryId:'00000000-0000-0000-0000-000000000001',
    points:[point],charts:[spec],chartUnavailableCode:null}
  const page = {snapshot,scopeId:'ORG',from:pin.from,through:pin.through,items:[item],nextCursor:null}
  assert.deepEqual(readAdditionalKpiPage(page,pin)?.items[0].charts,[spec])
  assert.equal(readAdditionalKpiPage({...page,scopeId:'OTHER'},pin),null)
  assert.equal(readAdditionalKpiPage({...page,items:[{...item,points:[{...point,definitionId:'other'}]}]},pin),null)
  assert.equal(readAdditionalKpiPage({...page,nextCursor:'P_SESSIONS'},pin),null)
  assert.equal(readAdditionalKpiPage(page,{...pin,after:'P_SESSIONS'}),null)
  for(const mutate of [
    c=>{c.type='line'},
    c=>{c.series[0].points[0].value='9007199254740993.126'},
    c=>{c.series[0].points[0].lineage.evidenceRef='other'},
    c=>{c.series[0].points[0].lineage.snapshotId='other'}
  ]) {
    const bad=structuredClone(spec);mutate(bad)
    const result=readAdditionalKpiPage({...page,items:[{...item,charts:[bad]}]},pin)
    assert.deepEqual(result?.items[0].points,[point])
    assert.deepEqual(result?.items[0].charts,[])
    assert.equal(result?.items[0].chartUnavailableCode,'chart_unavailable')
  }
  const empty={...item,outcome:'data_unavailable',points:[],charts:[],chartUnavailableCode:'data_unavailable'}
  assert.equal(readAdditionalKpiPage({...page,items:[empty]},pin)?.items[0].outcome,'data_unavailable')
})
