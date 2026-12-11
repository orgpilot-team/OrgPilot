import type { AccountSession } from '../../shared/session/account-session.ts'
import { dashboardAccessKey, fetchAccountSession } from '../../shared/session/account-session.ts'
import { productRequest, productUrl, ProductHttpError } from '../../shared/api/product-http.ts'
import type { QuestionHistoryItem, QuestionHistoryPage, QuestionStatusView, QuestionAdmissionView, ManagerQuestionRequest,
  ReportVersionPage, ReportVersionView, ScopedPublishedReportVersion, DocumentAdmission, DocumentStatusView,
  DecisionWorklistResponse } from '../../shared/api/account-contract.ts'
import { readQuestionStatus, readReportVersion } from '../../shared/api/presentation-validation.ts'

export type AssistantSession = AccountSession & { managerId: string; dashboard: NonNullable<AccountSession['dashboard']> }
const text = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0
function assert(value: unknown): asserts value {
  if (!value) throw new Error('Assistant response identity is invalid')
}
export async function assistantSession(key: string, signal: AbortSignal): Promise<AssistantSession> {
  const account = await fetchAccountSession(signal)
  if (account.kind === 'unauthenticated') throw new ProductHttpError(401)
  if (account.kind === 'unavailable' || account.kind === 'invalid') throw new ProductHttpError(503)
  if (account.kind !== 'authenticated' || dashboardAccessKey(account.session) !== key ||
    !account.session.managerId || !account.session.dashboard || !account.session.capabilities.includes('assistant'))
    throw new ProductHttpError(403)
  return account.session as AssistantSession
}
export async function questionHistory(s: AssistantSession, signal: AbortSignal,
  cursor?: { at: string; job: string }): Promise<QuestionHistoryPage> {
  const value = await productRequest<QuestionHistoryPage>('GetManagerQuestionHistory',
    productUrl('questions/history',{limit:50,beforeCreatedAt:cursor?.at,beforeJobId:cursor?.job}),signal)
  assert(value.managerId === s.managerId && value.organizationVersion === s.dashboard.organizationVersion &&
    value.policyVersion === s.dashboard.policyVersion && value.items.length <= 50 &&
    new Set(value.items.map(x=>x.jobId)).size === value.items.length &&
    value.items.every(x=>[x.jobId,x.questionId,x.conversationId,x.text,x.scopeId,x.snapshotId].every(text) &&
      Number.isFinite(Date.parse(x.createdAt)) && ['metrics','workflow','workload','workload-totals','sales-target','decision-effects'].includes(x.resource)) &&
    (value.nextBeforeCreatedAt === null) === (value.nextBeforeJobId === null))
  return value
}
export async function reportVersions(s: AssistantSession, signal: AbortSignal, beforeVersionRef?: string) {
  const value=await productRequest<ReportVersionPage>('GetReportVersions',
    productUrl('reports',{expectedSnapshotId:s.dashboard.snapshotId,limit:20,beforeVersionRef}),signal)
  assert(value.snapshotId===s.dashboard.snapshotId && value.scopeId===s.dashboard.scopeId &&
    value.items.length<=20 && new Set(value.items.map(x=>x.versionRef)).size===value.items.length &&
    value.items.every(x=>x.scopeId===s.dashboard.scopeId && x.policyVersion===s.dashboard.policyVersion &&
      x.organizationVersion===s.dashboard.organizationVersion &&
      [x.versionRef,x.reportId,x.snapshotId,x.dataThrough,x.publishedAt].every(text)))
  return value
}
export async function reportVersion(s: AssistantSession, item: ScopedPublishedReportVersion, signal: AbortSignal) {
  const raw=await productRequest<ReportVersionView>('GetReportVersion',
    productUrl('reports/version',{expectedSnapshotId:s.dashboard.snapshotId,versionRef:item.versionRef}),signal)
  const value=readReportVersion(raw,{contentType:'report',managerId:s.managerId,contentId:item.reportId,
    contentVersion:item.versionRef,scopeRef:item.scopeId,snapshotId:item.snapshotId,
    reportDay:Number(item.reportDay),organizationVersion:item.organizationVersion,policyVersion:item.policyVersion})
  assert(value)
  return value
}
export async function submitQuestion(s: AssistantSession, request: ManagerQuestionRequest, signal: AbortSignal) {
  assert(request.expectedSnapshotId===s.dashboard.snapshotId &&
    s.dashboard.visibleScopes.some(scope => scope.id === request.scopeId) &&
    (!request.expectedHistoricalSnapshotId || request.resource === 'metrics'))
  const value=await productRequest<QuestionAdmissionView>('SubmitManagerQuestion',productUrl('questions'),signal,
    {body:request,token:s.antiforgeryToken})
  assert(text(value.jobId))
  return value
}
export async function questionStatus(s: AssistantSession, item: QuestionHistoryItem, signal: AbortSignal) {
  const raw=await productRequest<QuestionStatusView>('GetManagerQuestionStatus',
    productUrl('questions/'+encodeURIComponent(item.jobId)),signal)
  const value=readQuestionStatus(raw,{jobId:item.jobId,questionId:item.questionId,managerId:s.managerId,
    scopeRef:item.scopeId,snapshotId:item.snapshotId})
  assert(value)
  return value
}
export async function uploadDocument(s: AssistantSession, report: ScopedPublishedReportVersion, file: File,
  prompt: string, signal: AbortSignal) {
  assert(report.snapshotId===s.dashboard.snapshotId && report.scopeId===s.dashboard.scopeId)
  const body=new FormData()
  body.set('requestId',crypto.randomUUID());body.set('reportId',report.reportId)
  body.set('text',prompt);body.set('file',file)
  return productRequest<DocumentAdmission>('SubmitManagerDocument',productUrl('documents'),signal,
    {body,token:s.antiforgeryToken,accept:[422]})
}
export function documentStatus(jobId: string, signal: AbortSignal) {
  return productRequest<DocumentStatusView>('GetManagerDocumentStatus',
    productUrl('documents/'+encodeURIComponent(jobId)),signal)
}
export function reviseDocument(s: AssistantSession, jobId: string, feedback: string, signal: AbortSignal) {
  return productRequest<DocumentAdmission>('ReviseManagerDocument',
    productUrl('documents/'+encodeURIComponent(jobId)+'/revise'),signal,
    {body:{requestId:crypto.randomUUID(),feedback},token:s.antiforgeryToken,accept:[422]})
}
export async function adoptDocument(s: AssistantSession, jobId: string, draftId: string, signal: AbortSignal) {
  const work=await productRequest<DecisionWorklistResponse>('GetDecisionWorklist',productUrl('decisions'),signal)
  const version=work.worklist.decisions.find(x=>x.id===draftId)?.cardVersion??null
  await productRequest<void>('AdoptManagerDocument',productUrl('documents/'+encodeURIComponent(jobId)+'/adopt'),signal,
    {body:{expectedCardVersion:version},token:s.antiforgeryToken})
}
export const pending = (state: string) => state==='ready'||state==='leased'
async function pause(signal: AbortSignal) {
  signal.throwIfAborted()
  await new Promise<void>((resolve,reject)=>{
    const stop=()=>{clearTimeout(timer);reject(signal.reason)}
    const timer=setTimeout(()=>{signal.removeEventListener('abort',stop);resolve()},2000)
    signal.addEventListener('abort',stop,{once:true})
  })
}

// A wall-clock deadline bounds the whole poll, including slow HTTP requests.
// Ending observation does not cancel the durable Backend job.
export async function pollJob<T extends { state: string }>(read: (signal: AbortSignal) => Promise<T>,
  update: (result: T) => void, signal: AbortSignal, deadline = AbortSignal.timeout(300_000)):
  Promise<'settled' | 'expired'> {
  const combined = AbortSignal.any([signal, deadline])
  try {
    while (true) {
      combined.throwIfAborted()
      const result = await read(combined)
      combined.throwIfAborted()
      update(result)
      if (!pending(result.state)) return 'settled'
      await pause(combined)
    }
  } catch (error) {
    signal.throwIfAborted()
    if (deadline.aborted) return 'expired'
    throw error
  }
}
