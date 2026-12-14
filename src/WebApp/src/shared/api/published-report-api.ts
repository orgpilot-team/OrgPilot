import type { ReportVersionPage, ReportVersionView, ScopedPublishedReportVersion } from './account-contract.ts'
import { readReportVersion } from './presentation-validation.ts'
import { productRequest, productUrl } from './product-http.ts'

export type ReportReadAccess = Readonly<{
  managerId: string
  dashboard: Pick<ScopedPublishedReportVersion, 'scopeId' | 'snapshotId' | 'organizationVersion' | 'policyVersion'>
}>

const defaultPageSize = 20

export async function reportVersions({ dashboard }: ReportReadAccess, signal: AbortSignal, beforeVersionRef?: string) {
  const page = await productRequest<ReportVersionPage>('GetReportVersions',
    productUrl('reports', { expectedSnapshotId: dashboard.snapshotId, beforeVersionRef }), signal)
  if (page.snapshotId !== dashboard.snapshotId || page.scopeId !== dashboard.scopeId || page.items.length > defaultPageSize ||
    new Set(page.items.map(item => item.versionRef)).size !== page.items.length ||
    page.items.some(item => item.scopeId !== dashboard.scopeId || item.policyVersion !== dashboard.policyVersion ||
      item.organizationVersion !== dashboard.organizationVersion ||
      [item.versionRef, item.reportId, item.snapshotId, item.dataThrough, item.publishedAt].some(value => !value.trim()))) {
    throw new Error('Published report directory identity is invalid')
  }
  return page
}

export async function readReportDirectory(access: ReportReadAccess, signal: AbortSignal) {
  const items = new Map<string, ScopedPublishedReportVersion>()
  let cursor: string | undefined
  do {
    const page = await reportVersions(access, signal, cursor)
    for (const item of page.items) {
      if (items.has(item.versionRef)) throw new Error('Published report directory repeated a version')
      items.set(item.versionRef, item)
    }
    cursor = page.nextBeforeVersionRef ?? undefined
    if (cursor !== undefined && cursor !== page.items.at(-1)?.versionRef) {
      throw new Error('Published report directory cursor is invalid')
    }
  } while (cursor !== undefined)
  return [...items.values()]
}

type BriefContent = Extract<ReportVersionView['presentation']['content'], { report_day: number }>
type PublishedReportView = ReportVersionView & { presentation: { content: BriefContent } }

export type PublishedReport = Readonly<{
  view: PublishedReportView
  exactValues: WeakMap<object, string>
}>

const jsonParseProvidesSource = JSON.parse('1', (_, value, context?: { source?: string }) => context?.source === '1') === true

function captureExactValues(original: BriefContent, json: string, exactValues: WeakMap<object, string>) {
  // Match complete JSON strings so a token inside report prose cannot be mistaken for a value field.
  const tokens = /("(?:[^"\\]|\\.)*")(\s*:\s*)(-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?)|"(?:[^"\\]|\\.)*"/g
  const withQuotedValues = json.replace(tokens, (token, key: string | undefined, colon: string, value: string) =>
    key && JSON.parse(key) === 'value' ? `${key}${colon}"${value}"` : token)
  type ExactRow = { value: string | null }
  const { presentation: { content: exact } }: { presentation: { content: {
    numbers: ExactRow[]; items: (ExactRow & { evidence?: ExactRow[] })[]
  } } } = JSON.parse(withQuotedValues)

  function capture(row: ContentRow, counterpart: ExactRow | undefined) {
    if (row.value !== null && typeof counterpart?.value === 'string') exactValues.set(row, counterpart.value)
  }
  original.numbers.forEach((row, index) => capture(row, exact.numbers[index]))
  original.items.forEach((item, index) => {
    const counterpart = exact.items[index]
    capture(item, counterpart)
    item.evidence?.forEach((row, index) => capture(row, counterpart.evidence?.[index]))
  })
}

type ContentRow = BriefContent['numbers'][number] | BriefContent['items'][number]

export async function readPublishedReport(access: ReportReadAccess, item: ScopedPublishedReportVersion,
  signal: AbortSignal): Promise<PublishedReport> {
  const exactValues = new WeakMap<object, string>()
  const expected = { contentType: 'report' as const, managerId: access.managerId, contentId: item.reportId,
    contentVersion: item.versionRef, scopeRef: item.scopeId, snapshotId: item.snapshotId,
    reportDay: Number(item.reportDay), organizationVersion: item.organizationVersion, policyVersion: item.policyVersion }
  const view = await productRequest<ReportVersionView | null>('GetReportVersion',
    productUrl('reports/version', { expectedSnapshotId: access.dashboard.snapshotId, versionRef: item.versionRef }), signal, {
      parseJson: json => {
        // The formal brief uses JSON numbers. Preserve their wire spelling for authoritative display.
        const parsed: unknown = JSON.parse(json, jsonParseProvidesSource
          ? function (this: object, key: string, value: unknown, context?: { source?: string }) {
            if (key === 'value' && typeof value === 'number' && context?.source) exactValues.set(this, context.source)
            return value
          } : undefined)
        const checked = readReportVersion(parsed, expected)
        if (!jsonParseProvidesSource && checked && 'report_day' in checked.presentation.content) {
          captureExactValues(checked.presentation.content, json, exactValues)
        }
        return checked
      },
    })
  if (!view || !('report_day' in view.presentation.content) || view.version.dataThrough !== item.dataThrough ||
    view.version.publishedAt !== item.publishedAt || view.version.versionKind !== item.versionKind ||
    view.version.restatementReason !== item.restatementReason || view.version.originalRef !== item.originalRef ||
    view.version.predecessorRef !== item.predecessorRef) throw new Error('Published report version identity is invalid')
  return { view: view as PublishedReportView, exactValues }
}

export async function reportVersion(access: ReportReadAccess, item: ScopedPublishedReportVersion, signal: AbortSignal) {
  return (await readPublishedReport(access, item, signal)).view
}
