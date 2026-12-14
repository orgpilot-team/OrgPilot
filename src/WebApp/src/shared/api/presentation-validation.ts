import type { ChartLineage, ChartSpec, ChartUnavailable, PresentationResponseOfJsonElement,
  QuestionStatusView, ReportVersionView } from './account-contract.ts'
import { isRecord, validateComponent, validateFormalContent } from './contract-validation.ts'

// Initial approved consumer safety bounds (Doc 17). A higher deployment-side limit
// does not silently expand the browser boundary; the chart is withheld instead.
const bounds = { charts: 10, series: 8, pointsPerSeries: 365, pointsPerChart: 2000,
  categories: 365, label: 256, lineage: 2000, bytes: 2 * 1024 * 1024 } as const

export function normalizedDecimal(value: string) {
  const trimmed = value.includes('.') ? value.replace(/0+$/, '').replace(/\.$/, '') : value
  return trimmed === '-0' ? '0' : trimmed
}

export function exactChartValue(value: string | null): number | null {
  if (value === null) return null
  const exact = normalizedDecimal(value)
  const numeric = Number(exact)
  const scale = exact.split('.')[1]?.length ?? 0
  return Number.isFinite(numeric) && scale <= 100 && normalizedDecimal(numeric.toFixed(scale)) === exact
    ? numeric : null
}

export type PresentationExpectation = Readonly<{
  contentType: 'report' | 'answer'
  managerId: string
  contentId: string
  contentVersion: string
  scopeRef: string
  snapshotId: string
}>

function text(value: unknown, max = bounds.label): value is string {
  return typeof value === 'string' && value.trim().length > 0 && value.length <= max &&
    !/[\u0000-\u001f\u007f-\u009f]/.test(value)
}
function orderedUnique(items: ReadonlyArray<{ id: string; order: number | string }>): boolean {
  return new Set(items.map(item => item.id)).size === items.length &&
    items.every((item, index) => text(item.id) && typeof item.order === 'number' &&
      (index === 0 || item.order > Number(items[index - 1].order)))
}
function lineageMatches(lineage: ChartLineage, chart: ChartSpec): boolean {
  return text(lineage.queryId) && text(lineage.evidenceRef) &&
    lineage.scopeRef === chart.scopeRef && lineage.snapshotId === chart.snapshotId &&
    lineage.sourceVersion === chart.sourceVersion && lineage.measureRef === chart.measureRef
}
function nonzero(value: string): boolean { return /[1-9]/.test(value) }
type ChartExpectation = Omit<PresentationExpectation, 'managerId' | 'contentType'> & {
  contentType: PresentationExpectation['contentType'] | 'dashboard'
}

export function chartMatches(chart: ChartSpec, context: ChartExpectation): boolean {
  if (chart.sourceKind !== context.contentType || chart.sourceId !== context.contentId ||
    chart.sourceVersion !== context.contentVersion || chart.scopeRef !== context.scopeRef ||
    chart.snapshotId !== context.snapshotId || !text(chart.chartId) || !text(chart.measureRef) ||
    !text(chart.titleFa) || !text(chart.unit) ||
    !/^.{1,100}\/[0-9a-f]{64}$/.test(chart.policyVersion) ||
    chart.axis.unit !== chart.unit ||
    chart.axis.displayPrecision != null && (typeof chart.axis.displayPrecision !== 'number' ||
      chart.axis.displayPrecision < 0 || chart.axis.displayPrecision > 28) ||
    chart.categories.length === 0 || chart.categories.length > bounds.categories ||
    chart.series.length === 0 || chart.series.length > bounds.series ||
    !orderedUnique(chart.categories) || !orderedUnique(chart.series) ||
    !chart.categories.every(category => text(category.labelFa))) return false
  if ((chart.type === 'bar' || chart.type === 'donut') && chart.series.length !== 1 ||
    (chart.type === 'grouped_bar' || chart.type === 'stacked_bar') && chart.series.length < 2) return false

  const references = new Set<string>()
  const add = (lineage: ChartLineage) => references.add(JSON.stringify([
    lineage.queryId, lineage.evidenceRef, lineage.scopeRef, lineage.snapshotId,
    lineage.sourceVersion, lineage.measureRef,
  ]))
  let points = 0
  for (const series of chart.series) {
    if (!text(series.labelFa) || series.unit !== chart.unit ||
      series.points.length !== chart.categories.length || series.points.length > bounds.pointsPerSeries ||
      (points += series.points.length) > bounds.pointsPerChart) return false
    for (let index = 0; index < series.points.length; index++) {
      const point = series.points[index]
      if (point.categoryId !== chart.categories[index].id || !lineageMatches(point.lineage, chart) ||
        point.displayText != null && !text(point.displayText)) return false
      // Values have already passed the exact string|null schema. Do not convert to JS numbers.
      if ((chart.type === 'donut' || chart.type === 'stacked_bar') && point.value === null ||
        chart.type === 'donut' && point.value !== null && point.value.startsWith('-') && nonzero(point.value)) return false
      add(point.lineage)
    }
  }
  if (chart.type === 'donut' && !chart.series[0].points.some(point =>
    point.value !== null && !point.value.startsWith('-') && nonzero(point.value))) return false
  if (chart.targetLine) {
    const target = chart.targetLine
    if (chart.type === 'donut' || chart.type === 'stacked_bar' || !text(target.id) ||
      !text(target.labelFa) || target.unit !== chart.unit || !lineageMatches(target.lineage, chart) ||
      target.displayText != null && !text(target.displayText)) return false
    add(target.lineage)
  }
  return references.size <= bounds.lineage &&
    (chart.emptyStateFa == null || text(chart.emptyStateFa))
}
function unavailable(id: string): ChartUnavailable {
  return { chartId: id, code: 'chart_unavailable', messageFa: 'نمودار در دسترس نیست.' }
}
function boundedSection(charts: readonly unknown[], unavailableCharts: readonly unknown[]): boolean {
  return charts.length + unavailableCharts.length <= bounds.charts &&
    new TextEncoder().encode(JSON.stringify({ charts, unavailableCharts })).length <= bounds.bytes
}
function sameIdentity(value: Record<string, unknown>, expected: PresentationExpectation): boolean {
  return value.contentType === expected.contentType && value.contentId === expected.contentId &&
    value.contentVersion === expected.contentVersion && value.scopeRef === expected.scopeRef &&
    value.snapshotId === expected.snapshotId && text(expected.managerId) && text(expected.contentId) &&
    text(expected.contentVersion) && text(expected.scopeRef) && text(expected.snapshotId)
}

/** Only call with the current authorized, pinned context, never with IDs inferred
 *  from an untrusted response. A valid result is still not an authorization grant.
 *  Reject invalid envelope/content; isolate independent chart failures. */
export function readPresentation(value: unknown,
  expected: PresentationExpectation): PresentationResponseOfJsonElement | null {
  if (!isRecord(value) || !sameIdentity(value, expected) || !Array.isArray(value.charts) ||
    !Array.isArray(value.unavailableCharts) ||
    !validateComponent('PresentationResponseOfJsonElement', { ...value, charts: [], unavailableCharts: [] }) ||
    !isRecord(value.content) || !validateFormalContent(expected.contentType, value.content) ||
    value.content.manager_id !== expected.managerId ||
    expected.contentType === 'answer' && value.content.question_id !== expected.contentId) return null
  const envelope = value as unknown as PresentationResponseOfJsonElement
  const ids = new Set<string>()
  let count = 0
  const valid: ChartSpec[] = []
  const rejected: ChartUnavailable[] = []
  // JSON network input is expected; malformed/unbounded sections cannot enter a cache.
  try {
    if (!boundedSection(value.charts, value.unavailableCharts)) {
      return { ...envelope, charts: [], unavailableCharts: [unavailable('chart-section')] }
    }
    for (const candidate of [...value.charts, ...value.unavailableCharts]) {
      if (!isRecord(candidate) || !text(candidate.chartId) || ids.has(candidate.chartId)) {
        return { ...envelope, charts: [], unavailableCharts: [unavailable('chart-section')] }
      }
      ids.add(candidate.chartId)
    }
    for (const candidate of value.charts) {
      const chart = candidate as ChartSpec
      if (validateComponent('ChartSpec', candidate) && chartMatches(chart, expected)) valid.push(chart)
      else rejected.push(unavailable(chart.chartId))
      count++
    }
    for (const candidate of value.unavailableCharts) {
      const item = candidate as ChartUnavailable
      rejected.push(validateComponent('ChartUnavailable', item) && text(item.code) && text(item.messageFa)
        ? item : unavailable(item.chartId))
      count++
    }
  } catch {
    return { ...envelope, charts: [], unavailableCharts: [unavailable('chart-section')] }
  }
  if (count > bounds.charts || !boundedSection(valid, rejected)) {
    return { ...envelope, charts: [], unavailableCharts: [unavailable('chart-section')] }
  }
  return { ...envelope, charts: valid, unavailableCharts: rejected }
}

export type ReportExpectation = PresentationExpectation & Readonly<{
  contentType: 'report'; reportDay: number; organizationVersion: string; policyVersion: string
}>
export function readReportVersion(value: unknown, expected: ReportExpectation): ReportVersionView | null {
  if (!isRecord(value) || !isRecord(value.version) ||
    !validateComponent('ScopedPublishedReportVersion', value.version) ||
    value.version.versionRef !== expected.contentVersion || value.version.reportId !== expected.contentId ||
    value.version.scopeId !== expected.scopeRef || value.version.snapshotId !== expected.snapshotId ||
    value.version.organizationVersion !== expected.organizationVersion ||
    value.version.policyVersion !== expected.policyVersion || value.version.reportDay !== expected.reportDay) return null
  const presentation = readPresentation(value.presentation, expected)
  if (!presentation || !('report_day' in presentation.content) ||
    presentation.content.report_day !== expected.reportDay) return null
  const result = { ...value, presentation }
  return validateComponent('ReportVersionView', result) ? result as unknown as ReportVersionView : null
}

export type QuestionExpectation = Readonly<{
  jobId: string; questionId: string; managerId: string; scopeRef: string; snapshotId: string
}>
export function readQuestionStatus(value: unknown, expected: QuestionExpectation): QuestionStatusView | null {
  if (!isRecord(value) || !text(expected.jobId) || !text(expected.questionId) || !text(expected.managerId)) return null
  if (value.state !== 'succeeded') {
    const pending = value.state === 'ready' || value.state === 'leased'
    const failed = value.state === 'failed' || value.state === 'blocked'
    return (pending && value.failureCode === null || failed && text(value.failureCode)) &&
      value.resultRef === null && value.validationReceiptRef === null &&
      value.answer === null && value.presentation == null && validateComponent('QuestionStatusView', value)
      ? value as unknown as QuestionStatusView : null
  }
  if (value.failureCode !== null || !text(value.validationReceiptRef) ||
    value.resultRef !== expected.jobId + '/answer' || !isRecord(value.answer) ||
    !validateFormalContent('answer', value.answer) || value.answer.manager_id !== expected.managerId ||
    value.answer.question_id !== expected.questionId) return null
  if (value.presentation == null) {
    return validateComponent('QuestionStatusView', value) ? value as unknown as QuestionStatusView : null
  }
  const presentation = readPresentation(value.presentation, { contentType: 'answer', managerId: expected.managerId,
    contentId: expected.questionId, contentVersion: value.resultRef,
    scopeRef: expected.scopeRef, snapshotId: expected.snapshotId })
  if (!presentation || JSON.stringify(presentation.content) !== JSON.stringify(value.answer)) return null
  const result = { ...value, presentation }
  return validateComponent('QuestionStatusView', result) ? result as unknown as QuestionStatusView : null
}
