import type { DashboardCatalogEntry, DashboardCatalogResponse, DashboardDatesResponse, DashboardHierarchyResponse,
  DashboardSalesTarget, DashboardWorkloadResponse, DashboardScopeResponse, DashboardScopeMetric, EvidenceSnapshot,
  DashboardMetricPoint, DashboardHistoryResponse, ChartSpec, AdditionalKpiPage, AdditionalKpiItem,
  DashboardChartPresentation } from '../../../shared/api/account-contract.ts'
import { productRequest, productUrl, ProductHttpError } from '../../../shared/api/product-http.ts'
import { isRecord, validateComponent } from '../../../shared/api/contract-validation.ts'
import { readDashboardDates, readDashboardHistory, readDashboardComparison, readDashboardSalesTarget } from '../../../shared/api/dashboard-validation.ts'
import { chartMatches, exactChartValue, normalizedDecimal } from '../../../shared/api/presentation-validation.ts'
import { dashboardAccessKey, fetchAccountSession } from '../../../shared/session/account-session.ts'
import type { AccountSession } from '../../../shared/session/account-session.ts'
import { isBusinessDate } from './dashboard-api-validation.ts'
import type { AnalyticalSnapshot, HistoryRow, KpiResult, ScopeEntry, TrendSeries } from './dashboard-analytics-model'
import { dashboardRanges } from './scoped-dashboard-model.ts'
import { additionalKpiEnvelope, readAdditionalKpiPage } from '../../../shared/api/additional-kpi-validation.ts'
import type { AdditionalDashboardData, KpiEvaluation, ScopedDashboardData, ScopedDashboardRootResult, ScopedDashboardResult, ScopedMetric } from './scoped-dashboard-model'
import type { ScopedDashboardRootRequest, ScopedDashboardRequest } from './scoped-dashboard-api'
import type { SeniorDashboardResult } from '../senior/senior-dashboard-model'

type Session = NonNullable<AccountSession['dashboard']>
type Pin = { snapshot: EvidenceSnapshot; cutoff: string; scopeId: string }
type Fence = { expectedSnapshotId: string; dataThrough?: string; expectedHistoricalSnapshotId?: string }
const unavailable: KpiResult = { status: 'unavailable', value: null }
const windows = ['day', 'history', 'rolling7', 'rolling30', 'month-to-date'] as const
const maxDays = 366
const iso = (day: number) => new Date(day).toISOString().slice(0, 10)
const shift = (date: string, days: number) => iso(Date.parse(date) + days * 86_400_000)
const same = (a: EvidenceSnapshot, b: EvidenceSnapshot) => a.id === b.id &&
  a.organizationVersion === b.organizationVersion && a.policyVersion === b.policyVersion
const snapshotOf = (d: Session): EvidenceSnapshot => ({ id: d.snapshotId, organizationVersion: d.organizationVersion, policyVersion: d.policyVersion })
const decimal = (n: unknown): n is string => typeof n === 'string' && /^-?(?:0|[1-9]\d*)(?:\.\d+)?$/.test(n) && Number.isFinite(Number(n))
const number = (n: string | null | undefined) => decimal(n) ? Number(n) : null
const text = (n: unknown): n is string => typeof n === 'string' && n.trim().length > 0
const pinMatches = (a: Pin, b: Pin) => same(a.snapshot, b.snapshot) && a.scopeId === b.scopeId && a.cutoff === b.cutoff

function assert(condition: unknown): asserts condition {
  if (!condition) throw new Error('Dashboard response differs from the authorized pin')
}

async function authorized(key: string, signal: AbortSignal): Promise<Session> {
  const account = await fetchAccountSession(signal)
  if (account.kind === 'unauthenticated') throw new ProductHttpError(401)
  if (account.kind === 'forbidden') throw new ProductHttpError(403)
  if (account.kind !== 'authenticated') throw new ProductHttpError(503)
  assert(account.session.dashboard && dashboardAccessKey(account.session) === key)
  return account.session.dashboard
}

function failure(error: unknown, signal: AbortSignal): 'unauthenticated' | 'forbidden' | 'conflict' | 'unavailable' | 'error' {
  signal.throwIfAborted()
  if (error instanceof ProductHttpError) {
    if (error.status === 401) return 'unauthenticated'
    if (error.status === 403) return 'forbidden'
    if (error.status === 409) return 'conflict'
    if (error.status === 404 || error.status === 503) return 'unavailable'
  }
  return 'error'
}

async function get<T>(operation: string, route: string, values: Record<string, string | number | undefined>, signal: AbortSignal) {
  return productRequest<T>(operation, productUrl('dashboard/' + route, values), signal)
}

async function catalog(d: Session, scopeId: string, expected: EvidenceSnapshot, signal: AbortSignal,
  fence: Fence, cutoff?: string): Promise<DashboardCatalogResponse> {
  assert(d.visibleScopes.some(s => s.id === scopeId))
  const value = await get<DashboardCatalogResponse>('GetDashboardCatalog', 'catalog', { ...fence, scopeId }, signal)
  assert(same(value.snapshot, expected) && value.scopeId === scopeId && isBusinessDate(value.cutoff) &&
    (!cutoff || cutoff === value.cutoff) && value.items.length <= 256 &&
    new Set(value.items.map(x => x.kpiId)).size === value.items.length)
  for (const item of value.items) {
    assert(text(item.kpiId) && text(item.definitionId) && text(item.label) && text(item.unit) &&
      text(item.sourceQueryId) && (item.direction === 1 || item.direction === -1) &&
      windows.includes(item.window as typeof windows[number]) &&
      [item.target, item.warn, item.crit].every(x => x === null || decimal(x)) &&
      [item.baseline,item.numerator,item.population].every(x => x == null || decimal(x)) &&
      [item.numerator,item.population].every(x => x == null || Number.isSafeInteger(Number(x)) && Number(x)>=0) &&
      (item.numerator == null || item.population != null && Number(item.numerator)<=Number(item.population)) &&
      (item.historyStart === null || isBusinessDate(item.historyStart) && item.historyStart <= value.cutoff) &&
      (item.referenceStatus === null || ['available','data_unavailable','no_population'].includes(item.referenceStatus)) &&
      (item.thresholdStatus === null || item.referenceStatus === 'available' &&
        ['normal','warning','critical'].includes(item.thresholdStatus)))
  }
  return value
}

async function hierarchy(d: Session, snapshot: EvidenceSnapshot, fence: Fence, signal: AbortSignal) {
  const value = await get<DashboardHierarchyResponse>('GetDashboardHierarchy', 'hierarchy', fence, signal)
  const nodes = value.hierarchy.nodes
  assert(same(value.snapshot, snapshot) && value.scopeId === d.scopeId &&
    nodes.some(n => n.id === d.scopeId) && new Set(nodes.map(n => n.id)).size === nodes.length &&
    nodes.every(n => d.visibleScopes.some(s => s.id === n.id)) &&
    nodes.every(n => n.parentId === null || nodes.some(parent => parent.id === n.parentId)))
  return nodes
}

async function readDates(d: Session, current: DashboardCatalogResponse, signal: AbortSignal) {
  const entries = new Map<string, DashboardDatesResponse['dates'][number]>()
  const expected = { snapshot: current.snapshot, scopeId: d.scopeId, cutoff: current.cutoff }
  // The endpoint is limited to 31 days per read. Keep at least the last 31 days,
  // and page backwards through the bounded available scalar history.
  const start = current.items.reduce((min, item) => item.historyStart && item.historyStart < min ? item.historyStart : min,
    shift(current.cutoff, -30))
  const earliest = start < shift(current.cutoff, 1-maxDays) ? shift(current.cutoff, 1-maxDays) : start
  let through = current.cutoff
  while (through >= earliest) {
    const from = shift(through,-30) < earliest ? earliest : shift(through,-30)
    const raw = await get<DashboardDatesResponse>('GetDashboardAvailableDates', 'dates',
      { from, through, expectedSnapshotId: d.snapshotId }, signal)
    const page = readDashboardDates(raw, { ...expected, from, through })
    assert(page)
    for (const entry of page.dates) {
      assert(!entries.has(entry.dataThrough))
      entries.set(entry.dataThrough, entry)
    }
    through = shift(from,-1)
  }
  if (!entries.has(current.cutoff)) entries.set(current.cutoff, { dataThrough: current.cutoff, snapshot: current.snapshot,
    versionKind: 'current', restatementReason: null })
  assert(same(entries.get(current.cutoff)!.snapshot, current.snapshot))
  return entries
}

export async function readDashboardReferenceDates(dashboard: Session, signal: AbortSignal) {
  const current = await catalog(dashboard, dashboard.scopeId, snapshotOf(dashboard), signal,
    { expectedSnapshotId: dashboard.snapshotId })
  return { cutoff: current.cutoff, dates: await readDates(dashboard, current, signal) }
}

function evaluation(item: DashboardCatalogEntry): KpiEvaluation {
  const direction = item.direction === -1 ? -1 : 1
  const target = number(item.target), warning = number(item.warn), critical = number(item.crit)
  const status = item.thresholdStatus === 'normal' || item.thresholdStatus === 'warning' || item.thresholdStatus === 'critical'
    ? item.thresholdStatus : null
  if (item.rule.startsWith('dow_baseline:')) {
    const limit=number(item.rule.slice('dow_baseline:'.length))
    if(limit!==null&&limit>=0)return {kind:'weekday-baseline',direction,status,baseline:number(item.baseline),adverseDeviationLimit:limit}
  }
  if (target !== null && warning !== null && critical !== null) return { kind: 'threshold', direction, target, warning, critical, status }
  return { kind: 'informational', direction, status: null }
}

function seriesFor(rows: readonly HistoryRow[], range: number, comparable: boolean, bounded: boolean): TrendSeries {
  const current = range === 0 ? rows : rows.slice(-range)
  const previous = range > 0 && rows.length >= range*2 ? rows.slice(rows.length-range*2,rows.length-range) : []
  const hasPrevious = comparable && previous.length === current.length && current.length > 0 &&
    [...current,...previous].every(row => row.current.status === 'available')
  return { range, hasPrevious,
    rows: current.map((row,i) => ({...row, previousDate: hasPrevious ? previous[i].date : null,
      previous: hasPrevious ? previous[i].current.value : null,
      ...(hasPrevious && previous[i].evidence ? { previousEvidence: previous[i].evidence } : {}) })),
    coverageNotice: range === 0 && bounded ? 'تاریخچهٔ قابل دریافت به ۳۶۶ روز محدود شده است'
      : current.some(row => row.current.status !== 'available') || range > current.length
        ? 'در بخشی از بازه دادهٔ معتبر در دسترس نیست' : null,
    comparisonNotice: hasPrevious ? null : 'مقایسهٔ معتبر این دوره از بک‌اند تأیید نشده است' }
}

function metric(batch: DashboardScopeMetric, pin: Pin): ScopedMetric {
  const item=batch.definition
  const {cutoff}=pin
  const historyStart=item.historyStart??cutoff
  const from=historyStart<shift(cutoff,1-maxDays)?shift(cutoff,1-maxDays):historyStart
  assert(batch.from===from && batch.historyPages.length<=12 &&
    (item.historyStart===null)===(batch.historyPages.length===0))
  const values = new Map<string, { point: DashboardMetricPoint; readQueryId: string }>()
  let beforePeriod:string|undefined
  for(const [index,raw] of batch.historyPages.entries()){
    const page=readDashboardHistory(raw,{...pin,from,through:cutoff,measure:item.kpiId,
      dimensionType:null,dimensionValue:null,limit:31,beforePeriod})
    assert(page && page.truncated===(index<batch.historyPages.length-1))
    for(const point of page.points){
      assert(point.definitionId===item.definitionId && point.unit===item.unit &&
        point.sourceQueryId===item.sourceQueryId && !values.has(point.period))
      values.set(point.period, { point, readQueryId: page.queryId })
    }
    beforePeriod=page.nextBeforePeriod??undefined
  }
  assert(values.size<=maxDays)
  const rows: HistoryRow[] = []
  for (let date=from;date<=cutoff;date=shift(date,1)) {
    const observation = values.get(date)
    const current: KpiResult = observation ? {status:'available',value:observation.point.value} :
      date === cutoff && item.referenceStatus === 'no_population' ? {status:'not-computable',value:null} :
      date === cutoff && item.referenceStatus === 'data_unavailable' ? {status:'missing-source',value:null} : unavailable
    rows.push({date,current,previous:null,previousDate:null,
      ...(observation ? { evidence: { pointId: observation.point.id, readQueryId: observation.readQueryId } } : {})})
  }
  const reference = rows.at(-1)!.current
  assert((item.referenceStatus === 'available') === (reference.status === 'available'))
  const series: TrendSeries[]=[]
  const seen=new Set<number>()
  for(const {value:range} of dashboardRanges){
    const fromDate=shift(cutoff,1-range)
    const raw=range>0?batch.comparisons.find(c=>c.current.from===fromDate):undefined
    let comparable=false
    if(raw){
      const checked=readDashboardComparison(raw,{...pin,measure:item.kpiId,from:fromDate,through:cutoff})
      assert(checked && rows.length>=range*2)
      seen.add(range)
      comparable=checked.outcome==='available' && checked.definitionId===item.definitionId && checked.unit===item.unit
    }
    series.push(seriesFor(rows,range,comparable,from!==historyStart))
  }
  assert(seen.size===batch.comparisons.length)
  return { id:item.kpiId,label:item.label,name:item.label,unit:item.unit === '%' ? 'درصد' : item.unit,
    reference,series,window:item.window as ScopedMetric['window'],evaluation:evaluation(item), support:{numerator:number(item.numerator),population:number(item.population)},
    evidence: { snapshotId: pin.snapshot.id, scopeId: pin.scopeId, definitionId: item.definitionId,
      sourceQueryId: item.sourceQueryId, unit: item.unit } }
}

async function additionalFor(pin: Pin, fence: Fence, signal: AbortSignal): Promise<AdditionalDashboardData> {
  const through = pin.cutoff, from = shift(through, -29)
  const items: AdditionalKpiItem[] = []
  let after: string | undefined
  try {
    do {
      const path = productUrl('dashboard/additional-kpis', { ...fence, scopeId: pin.scopeId, from, through, after, limit: 5 })
      const raw = await productRequest<AdditionalKpiPage>('GetDashboardAdditionalKpis', path, signal,
        { responseForValidation: additionalKpiEnvelope })
      const page = readAdditionalKpiPage(raw, { ...pin, from, through, after, limit: 5 })
      assert(page)
      items.push(...page.items.map(item => ({ ...item, chartPresentation:
        readTrendPresentation(item.chartPresentation, false, item.points, pin.snapshot.id, pin.cutoff) })))
      assert(items.length <= 256)
      after = page.nextCursor ?? undefined
    } while (after)
    return { kind: 'available', items, from, through }
  } catch (error) {
    const kind = failure(error, signal)
    if (kind === 'unauthenticated' || kind === 'forbidden' || kind === 'conflict') throw error
    return { kind: 'unavailable' }
  }
}

async function dataFor(catalog: DashboardCatalogResponse, fence: Fence,
  nodes: DashboardHierarchyResponse['hierarchy']['nodes'], signal: AbortSignal): Promise<ScopedDashboardData> {
  const metrics: ScopedMetric[]=[]
  let after:string|undefined
  do {
    const page=await get<DashboardScopeResponse>('GetDashboardScope','scope',
      {...fence,scopeId:catalog.scopeId,after},signal)
    assert(pinMatches(page,catalog) && page.items.length<=8 &&
      (page.nextCursor===null || page.items.length===8 && page.nextCursor===page.items.at(-1)?.definition.kpiId))
    for(const item of page.items){
      const expected=catalog.items[metrics.length]
      assert(expected && JSON.stringify(expected)===JSON.stringify(item.definition))
      metrics.push(metric(item,catalog))
    }
    assert(metrics.length<=catalog.items.length && (page.nextCursor===null || page.nextCursor!==after))
    after=page.nextCursor??undefined
  } while(after)
  assert(metrics.length===catalog.items.length)
  const children: ScopeEntry[] = nodes.filter(node=>node.parentId===catalog.scopeId)
    .map(node=>({id:node.id,name:node.id,acceptsChildren:node.presentationClassification!=='terminal'}))
  const historyStart = catalog.items.reduce<string|null>((first,item)=>item.historyStart && (!first || item.historyStart<first) ? item.historyStart : first,null)
  const additional = await additionalFor(catalog, fence, signal)
  const specialized = metrics.filter(m => !m.id.startsWith('P_'))
  return {children,metrics:specialized,historyStart,groups:windows.flatMap(window=>{
      const metricIds=specialized.filter(m=>m.window===window).map(m=>m.id)
      const labels:Record<typeof windows[number],string>={day:'روزانه',history:'تجمعی',rolling7:'هفت‌روزه',rolling30:'سی‌روزه','month-to-date':'ماه تا تاریخ مرجع'}
      return metricIds.length?[{label:labels[window],metricIds}]:[]
    }),
    correctedMetricIds:[], additional}
}

function fenceFor(d: Pick<Session, 'snapshotId'>, pin: EvidenceSnapshot, cutoff: string): Fence {
  return pin.id === d.snapshotId ? {expectedSnapshotId:d.snapshotId}
    : {expectedSnapshotId:d.snapshotId,dataThrough:cutoff,expectedHistoricalSnapshotId:pin.id}
}

export async function fetchBackendDashboardRoot(signal: AbortSignal, request: ScopedDashboardRootRequest): Promise<ScopedDashboardRootResult> {
  try {
    assert(!request.beforeArrival)
    const d = await authorized(request.authorizationKey,signal)
    assert(request.scopeId===d.scopeId)
    const current = await catalog(d,d.scopeId,snapshotOf(d),signal,{expectedSnapshotId:d.snapshotId})
    const dates = await readDates(d,current,signal)
    const selected = dates.get(request.date ?? current.cutoff)
    if (!selected) return {kind:'unavailable'}
    const fence = fenceFor(d,selected.snapshot,selected.dataThrough)
    const pin = selected.snapshot.id === current.snapshot.id ? current :
      await catalog(d,d.scopeId,selected.snapshot,signal,fence,selected.dataThrough)
    const nodes = await hierarchy(d,pin.snapshot,fence,signal)
    const data = await dataFor(pin,fence,nodes,signal)
    const snapshot: AnalyticalSnapshot = {snapshotId:pin.snapshot.id,evidenceSnapshot:pin.snapshot,referenceDate:pin.cutoff,
      dataCutoff:pin.cutoff,revisionMorning:null,restatementReason:selected.restatementReason}
    let workload: Extract<ScopedDashboardRootResult,{kind:'available'}>['workload']
    if (d.managedScopeType==='team') {
      const value = await get<DashboardWorkloadResponse>('GetDashboardWorkload','workload',{...fence,scopeId:d.scopeId},signal)
      assert(pinMatches(value,pin) && ['available','data_unavailable'].includes(value.outcome) &&
        (value.outcome==='available')===(value.rows.length>0) &&
        new Set(value.rows.map(row=>row.memberId)).size===value.rows.length &&
        value.rows.every(row=>text(row.memberId) && typeof row.openTasks==='number' && Number.isSafeInteger(row.openTasks) && row.openTasks>=0))
      workload = value.outcome==='available' ? {kind:'available',rows:value.rows.map(row=>({member_id:row.memberId,open_tasks:Number(row.openTasks)}))}
        : {kind:'unavailable'}
    }
    let salesTarget: DashboardSalesTarget | undefined
    if(d.managedScopeType==='unit') {
      try {
        const raw = await get<DashboardSalesTarget>('GetDashboardSalesTarget','sales-target',{...fence,scopeId:d.scopeId},signal)
        const checked=readDashboardSalesTarget(raw,pin)
        assert(checked)
        salesTarget=checked
      } catch(error) {
        // This resource is only applicable to its existing server-authorized sales scope.
        if (!(error instanceof ProductHttpError && error.status===403)) throw error
      }
    }
    return {kind:'available',scope:{id:d.scopeId,name:d.scopeDisplayName,acceptsChildren:d.managedScopeType!=='team'},
      snapshot,referenceDates:[...dates.keys()].sort().reverse(),correctionArrivalDate:null,data,mocked:false,workload,salesTarget}
  } catch(error) { return {kind:failure(error,signal)} }
}

export async function fetchBackendDashboardScope(signal: AbortSignal, request: ScopedDashboardRequest): Promise<ScopedDashboardResult> {
  try {
    assert(!request.beforeArrival)
    const d = await authorized(request.authorizationKey,signal)
    if(!d.visibleScopes.some(s=>s.id===request.scopeId)) return {kind:'forbidden'}
    const current = await catalog(d,d.scopeId,snapshotOf(d),signal,{expectedSnapshotId:d.snapshotId})
    const dates = await readDates(d,current,signal)
    const selected=dates.get(request.snapshot.referenceDate)
    if (!selected || selected.snapshot.id!==request.snapshot.snapshotId) return {kind:'conflict'}
    const fence=fenceFor(d,selected.snapshot,selected.dataThrough)
    const nodes=await hierarchy(d,selected.snapshot,fence,signal)
    if(!nodes.some(node=>node.id===request.scopeId)) return {kind:'inactive'}
    const pin=await catalog(d,request.scopeId,selected.snapshot,signal,fence,selected.dataThrough)
    return {kind:'available',data:await dataFor(pin,fence,nodes,signal)}
  } catch(error) { return {kind:failure(error,signal)} }
}

export async function fetchBackendSeniorDashboard(signal: AbortSignal, authorizationKey: string,
  date: string | undefined, beforeArrival: boolean): Promise<SeniorDashboardResult> {
  try {
    const d=await authorized(authorizationKey,signal)
    if(d.managedScopeType!=='organization') return {kind:'forbidden'}
    const result=await fetchBackendDashboardRoot(signal,{scopeId:d.scopeId,authorizationKey,date,beforeArrival})
    if(result.kind!=='available') return {kind:result.kind==='conflict'?'error':result.kind}
    const {snapshot,data}=result
    const find=(id:string)=>data.metrics.find(m=>m.id===id)
    const value=(id:string)=>find(id)?.reference??unavailable
    const unit=(id:string)=>find(id)?.unit??''
    const target=(id:string)=>{const e=find(id)?.evaluation;return e?.kind==='threshold'?e.target:null}
    const revenue='K_ORG_NET_REV',orders='K_ORG_ORDERS',attainment='K_ORG_REV_MTD_ATTAIN',
      delivery='K_ORG_ONTIME',csat='K_ORG_CSAT',response='K_ORG_FRT_MED'
    const e=find(attainment)?.evaluation
    const threshold=e?.kind==='threshold' && (e.status==='warning'||e.status==='critical') ?
      {status:e.status,value:e.status==='critical'?e.critical:e.warning,
        atThreshold:Number(value(attainment).value)===(e.status==='critical'?e.critical:e.warning)} : null
    return {kind:'available',mocked:false,referenceDates:result.referenceDates,data:{
      ...snapshot,correction:null,additional:data.additional,
      financial:{revenue:value(revenue),revenueUnit:unit(revenue),orders:value(orders),ordersUnit:unit(orders),orderBaseline:(()=>{const e=find(orders)?.evaluation;return e?.kind==='weekday-baseline'?e.baseline:null})(),
        attainment:value(attainment),attainmentUnit:unit(attainment),attainmentTarget:target(attainment),threshold},
      operational:{delivery:value(delivery),deliveryUnit:unit(delivery),deliveryTarget:target(delivery),
        deliveryStatus:find(delivery)?.evaluation.status??null,onTime:find(delivery)?.support?.numerator??null,delivered:find(delivery)?.support?.population??null,csat:value(csat),csatUnit:unit(csat),
        csatTarget:target(csat),responses:find(csat)?.support?.population??null,responseTime:value(response),responseUnit:unit(response),responseTarget:target(response)},
      trend:{metrics:data.metrics.filter(m => [revenue, orders, attainment, delivery, csat, response].includes(m.id)),
        ranges:dashboardRanges,defaultRange:30,evidenceScope:d.scopeDisplayName,
        evidenceSource:'تاریخچهٔ شاخص‌های اعتبارسنجی‌شده در بک‌اند'},units:data.children,
    }}
  } catch(error) { const kind=failure(error,signal);return {kind:kind==='conflict'?'error':kind} }
}

export type DashboardTrendChartRequest = Pin & {
  currentSnapshotId: string
  measure: string
  unit: string
  definitionId: string
  sourceQueryId: string
  rows: readonly HistoryRow[]
  compare?: boolean
}

export type DashboardTrendChartResult =
  | { kind: 'available'; chart: ChartSpec; queryId: string; rows: readonly HistoryRow[]; presentation?: DashboardChartPresentation }
  | { kind: 'unavailable'; evidence?: { queryId: string; rows: readonly HistoryRow[] } }
  | { kind: 'conflict' | 'unauthenticated' | 'forbidden' }

function historyEnvelope(value: unknown) {
  if (!isRecord(value)) return value
  const envelope = { ...value }
  delete envelope.chart
  delete envelope.chartUnavailableCode
  delete envelope.chartComparisonEvidence
  delete envelope.chartPresentation
  return envelope
}

function validTrendChart(chart: ChartSpec, request: DashboardTrendChartRequest, current: readonly DashboardMetricPoint[],
  previous: readonly DashboardMetricPoint[]) {
  if (!validateComponent('ChartSpec', chart) || !/^[0-9a-f]{64}$/.test(chart.sourceVersion) ||
    !chartMatches(chart, { contentType: 'dashboard', contentId: 'history/' + request.measure,
    contentVersion: chart.sourceVersion, scopeRef: request.scopeId, snapshotId: request.snapshot.id }) ||
    chart.measureRef !== request.measure || chart.unit !== request.unit || chart.targetLine !== null ||
    chart.categories.length !== current.length || (request.compare
      ? !['line', 'grouped_bar'].includes(chart.type) || chart.series.length !== 2 ||
        chart.series[0].id !== 'current' || chart.series[1].id !== 'previous' || previous.length !== current.length
      : !['line', 'bar'].includes(chart.type) || chart.series.length !== 1 || chart.series[0].id !== request.measure)) return false

  return chart.series.every((series, seriesIndex) => (seriesIndex === 0 ? current : previous).every((row, i) => {
    const point = series.points[i]
    const exact = normalizedDecimal(row.value)
    return chart.categories[i].id === current[i].period && (chart.axis.displayPrecision ?? null) === row.precision &&
      point.value !== null && normalizedDecimal(point.value) === exact && exactChartValue(row.value) !== null &&
      point.lineage.queryId === row.sourceQueryId && point.lineage.evidenceRef === row.id
  }))
}

function boundPoint(point: DashboardMetricPoint, request: DashboardTrendChartRequest) {
  return point.definitionId === request.definitionId && point.sourceQueryId === request.sourceQueryId && point.unit === request.unit
}

function readTrendComparison(raw: DashboardHistoryResponse['chartComparisonEvidence'],
  page: DashboardHistoryResponse, request: DashboardTrendChartRequest) {
  if (!raw || !validateComponent('DashboardChartComparisonEvidence', raw)) return null
  const { current, previous } = raw
  const limit = request.rows.length
  if (current.from !== page.from || current.through !== page.through || current.queryId !== page.queryId ||
    previous.from !== shift(page.from, -limit) || previous.through !== shift(page.from, -1) ||
    previous.queryId === current.queryId || previous.points.length !== limit) return null

  const { chart: _chart, ...envelope } = page
  const prior = readDashboardHistory({ ...envelope, ...previous,
    outcome: 'available', truncated: false, nextBeforePeriod: null, nextAfterDimensionValue: null },
    { ...request, from: previous.from, through: previous.through, dimensionType: null, dimensionValue: null, limit })
  if (!prior) return null
  const previousRows = new Map(request.rows.map(row => [row.previousDate, row]))
  if (prior.points.some(point => {
    const row = previousRows.get(point.period)
    return !boundPoint(point, request) || row?.previousEvidence?.pointId !== point.id || !decimal(row.previous) ||
      normalizedDecimal(row.previous) !== normalizedDecimal(point.value) || row.date !== shift(point.period, limit)
  })) return null
  return { queryId: prior.queryId, points: [...prior.points].reverse() }
}

function readTrendPresentation(raw: DashboardChartPresentation | null | undefined, compare: boolean,
  points: readonly DashboardMetricPoint[], snapshotId: string, cutoff: string) {
  if (!raw || !validateComponent('DashboardChartPresentation', raw) || raw.comparison !== compare) return undefined
  const dates = new Map(points.map(point => [point.period, point]))
  return { ...raw, references: raw.references.filter(reference => {
    const point = dates.get(reference.date)
    return point && reference.date === cutoff &&
      raw.references.filter(item => item.kind === reference.kind).length === 1 &&
      decimal(reference.value) && reference.snapshotId === snapshotId && reference.unit === point.unit &&
      reference.definitionId === point.definitionId && reference.sourceQueryId === point.sourceQueryId &&
      reference.evidenceRef === point.id
  }) }
}

export async function fetchBackendDashboardTrendChart(signal: AbortSignal,
  request: DashboardTrendChartRequest): Promise<DashboardTrendChartResult> {
  const { snapshot, scopeId, cutoff: through, measure } = request
  const limit = request.rows.length
  const from = request.rows[0]?.date
  if (!from || limit > maxDays || from !== shift(through, 1 - limit)) return { kind: 'unavailable' }
  try {
    const path = productUrl('dashboard/history', {
      ...fenceFor({ snapshotId: request.currentSnapshotId }, snapshot, through), scopeId, measure, from, through, limit,
      includeChart: 'true', chartComparison: request.compare ? 'true' : undefined,
    })
    const raw = await productRequest<DashboardHistoryResponse>('GetDashboardMetricHistory', path, signal,
      { responseForValidation: historyEnvelope })
    const page = readDashboardHistory(historyEnvelope(raw), { snapshot, scopeId, cutoff: through, from, through, measure, limit,
      dimensionType: null, dimensionValue: null })
    if (!page) return { kind: 'conflict' }
    const rootRows = new Map(request.rows.map(row => [row.date, row]))
    if (page.points.some(point => {
      const root = rootRows.get(point.period)
      return root?.evidence?.pointId !== point.id || root.current.value === null ||
        normalizedDecimal(root.current.value) !== normalizedDecimal(point.value) ||
        !boundPoint(point, request)
    })) return { kind: 'conflict' }

    const { chart, chartUnavailableCode } = raw
    const { queryId } = page
    const points = [...page.points].reverse()
    const rootObservations = request.rows.filter(row => row.current.status === 'available').length
    if (page.truncated || points.length !== rootObservations) return { kind: 'unavailable' }

    const comparison = request.compare ? readTrendComparison(raw.chartComparisonEvidence, page, request) : null
    const observations = new Map(points.map(point => [point.period, point]))
    const previous = new Map(comparison?.points.map(point => [point.period, point]))
    const rows: HistoryRow[] = request.rows.map(row => {
      const point = observations.get(row.date)
      const prior = row.previousDate ? previous.get(row.previousDate) : undefined
      const current = point ? { status: 'available' as const, value: point.value } : row.current
      return { date: row.date, current, previous: row.previous, previousDate: row.previousDate,
        previousEvidence: prior && comparison ? { pointId: prior.id, readQueryId: comparison.queryId } : row.previousEvidence,
        ...(point ? { evidence: { pointId: point.id, readQueryId: queryId } } : {}) }
    })
    if (!chart || chartUnavailableCode != null || !validTrendChart(chart, request, points, comparison?.points ?? [])) {
      return { kind: 'unavailable', evidence: { queryId, rows } }
    }
    const presentation = readTrendPresentation(raw.chartPresentation, Boolean(request.compare), points, snapshot.id, through)
    return { kind: 'available', chart, queryId, rows, ...(presentation ? { presentation } : {}) }
  } catch (error) {
    const kind = failure(error, signal)
    return { kind: kind === 'error' ? 'unavailable' : kind }
  }
}
