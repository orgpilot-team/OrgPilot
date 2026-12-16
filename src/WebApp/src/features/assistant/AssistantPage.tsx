import { ArrowsAltOutlined, CloseOutlined, FileTextOutlined, HistoryOutlined, PlusOutlined, PushpinFilled, PushpinOutlined, ShrinkOutlined } from '@ant-design/icons'
import { Button, Input } from 'antd'
import { useEffect, useRef, useState } from 'react'
import type { KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent } from 'react'
import { DecisionComposer } from '../../shared/design-system/patterns/DecisionComposer'
import { NavigationHistorySidebar } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import type { LuminousChatAttachment } from '../../shared/design-system/patterns/LuminousChatComposer'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import type { QuestionHistoryItem, QuestionStatusView, ScopedPublishedReportVersion,
  DocumentStatusView } from '../../shared/api/account-contract'
import { ProductCharts } from '../../shared/visualization/charts/ProductCharts'
import { readReportDirectory } from '../../shared/api/published-report-api'
import { chartCategoryDate, fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { SupportReviews } from '../decisions/SupportReviews'
import { humanControl, weeklyCard, WeeklyDecision } from '../decisions/WeeklyDecision'
import { useWeeklyDecisions } from '../decisions/weekly'
import { WeeklyAnswer, weeklyBlocks } from './WeeklyAnswer'
import { requestsDecisionCard } from '../decisions/card-request'
import { HybridEntry } from './HybridEntry'
import { ConversationTranscript } from './ConversationTranscript'
import type { ConversationMessage } from './ConversationTranscript'
import { assistantSession, questionHistory, reportVersion, submitQuestion, questionStatus, uploadDocument,
  documentStatus, reviseDocument, adoptDocument, pollJob, pending } from './assistant-backend-api'
import type { AssistantSession } from './assistant-backend-api'
import { ProductHttpError } from '../../shared/api/product-http'
import { questionContext } from './question-context'
import { documentAccept, documentAttachmentIssue } from './document-attachment'
import type { AssistantActivity } from './AssistantPersona'
import { useAssistantPanel } from '../../app/shell/assistant-panel-context'
import type { AssistantPanelMode } from '../../app/shell/assistant-panel-context'
import './assistant.css'

const statusLabels:Record<string,string>={ready:'پرسش دریافت شد · در انتظار پاسخ',leased:'در انتظار نتیجهٔ تحلیل داده‌های مجاز',failed:'پردازش ناموفق بود',blocked:'پردازش متوقف شده',
  succeeded:'پاسخ آماده است'}
const failureLabels: Readonly<Record<string,string>> = {
  'input-limit':'حجم ورودی از ظرفیت تنظیم‌شدهٔ مدل بیشتر است. متن کوتاه‌تری انتخاب کنید.',
  'budget-exhausted':'سقف بودجهٔ مدل به پایان رسیده است.',
  'budget-context-unavailable':'تنظیمات بودجهٔ مدل در دسترس نیست.',
  'provider-http':'سرویس پاسخ‌گویی در دسترس نیست. کمی بعد دوباره تلاش کنید.',
  'transport-unknown':'ارتباط با سرویس مدل برقرار نشد یا پاسخ کامل دریافت نشد.',
  'invalid-usage':'سرویس مدل اطلاعات مصرف معتبر ارائه نکرد.',
  'invalid-completion':'پاسخ مدل ناقص یا نامعتبر بود.',
  'invalid-model-route':'مدل پاسخ را در قالب قابل پردازش ارائه نکرد.',
  'usage-bound-exceeded':'مصرف مدل از سقف تنظیم‌شده فراتر رفت.',
  'cutoff':'مهلت پردازش پرسش پایان یافت.',
  'response-limit':'حجم پاسخ مدل از حد مجاز بیشتر بود.',
  'call-exhausted':'تعداد تلاش‌های مجاز فراخوانی مدل پایان یافت.',
  'authorization-denied':'دسترسی به کانتکست یا نسخهٔ گزارش تأیید نشد.',
  'validation-rejected':'نتوانستم پاسخ را با داده‌های موجود تأیید کنم. شاخص و بازهٔ زمانی را مشخص کنید.',
}
const clock = new Intl.DateTimeFormat('en-GB',{hour:'2-digit',minute:'2-digit',timeZone:'Asia/Tehran'})
function AnswerDetail({status}:{status:QuestionStatusView}) {
  const answer=status.answer
  if(answer?.definition_used_fa?.startsWith('{"tool":')) return <WeeklyAnswer status={status}/>
  return <>{answer?.definition_used_fa&&<details>
      <summary>شواهد و شناسهٔ پرس‌وجوها</summary>
      <p style={{whiteSpace:'pre-wrap',overflowWrap:'anywhere'}}>{answer.definition_used_fa}</p>
    </details>}
    {answer?.rows&&answer.rows.length>0&&<details><summary>{answer.definition_used_fa?'داده‌های آخرین روز و مرجع پرس‌وجو':'داده‌های مجاز پاسخ'}</summary>
      <pre style={{whiteSpace:'pre-wrap',overflowWrap:'anywhere'}}>{JSON.stringify(answer.rows,null,2)}</pre></details>}
    {status.presentation&&<div className="didrah-assistant-answer-charts">
      <ProductCharts charts={status.presentation.charts} unavailable={status.presentation.unavailableCharts}
        requireExactPlot formatCategory={chartCategoryDate} adaptiveLineAxis/>
    </div>}
  </>
}

type AssistantPageProps = Readonly<{
  params: URLSearchParams
  onParamsChange: (params: URLSearchParams) => void
  mode: AssistantPanelMode
  pinned: boolean
  width: number
  onClose: () => void
  onTogglePin: () => boolean
  onToggleMaximize: () => void
  onHeaderPointerDown: (event: ReactPointerEvent<HTMLDivElement>) => void
  onHeaderPointerMove: (event: ReactPointerEvent<HTMLDivElement>) => void
  onHeaderPointerUp: (event: ReactPointerEvent<HTMLDivElement>) => void
  onResizePointerDown: (event: ReactPointerEvent<HTMLButtonElement>) => void
  onResizePointerMove: (event: ReactPointerEvent<HTMLButtonElement>) => void
  onResizePointerUp: (event: ReactPointerEvent<HTMLButtonElement>) => void
  onResizeKeyDown: (event: ReactKeyboardEvent<HTMLButtonElement>) => void
  onActivityChange: (activity: AssistantActivity) => void
}>

export function AssistantPage(props: AssistantPageProps) {
  const {dashboardAccessKey:key,readSuspended}=usePresentationContext()
  return <AssistantContent key={key??'no-access'} accessKey={key} readSuspended={readSuspended} {...props}/>
}

function AssistantContent({accessKey:key, params, onParamsChange, mode, pinned, width, readSuspended, onClose, onTogglePin, onToggleMaximize,
  onHeaderPointerDown, onHeaderPointerMove, onHeaderPointerUp, onResizePointerDown, onResizePointerMove,
  onResizePointerUp, onResizeKeyDown, onActivityChange}:AssistantPageProps & {accessKey:string|null;readSuspended:boolean}) {
  const contextKey=params.toString()
  const initialDraft=params.get('measure')?'لطفاً شاخص '+params.get('measure')+' را تحلیل کنید.':''
  const [renderedContextKey,setRenderedContextKey]=useState(contextKey)
  const [draftState,setDraftState]=useState({key:contextKey,value:initialDraft})
  const draft=draftState.key===contextKey?draftState.value:initialDraft
  const setDraft=(value:string)=>setDraftState({key:contextKey,value})
  const [attachmentState,setAttachmentState]=useState<{key:string;value:LuminousChatAttachment[]}>({key:contextKey,value:[]})
  const attachments=attachmentState.key===contextKey?attachmentState.value:[]
  const setAttachments=(update:LuminousChatAttachment[]|((current:LuminousChatAttachment[])=>LuminousChatAttachment[]))=>{
    setAttachmentState(current=>{
      const currentValue=current.key===contextKey?current.value:[]
      return {key:contextKey,value:typeof update==='function'?update(currentValue):update}
    })
  }
  const [session,setSession]=useState<AssistantSession>()
  const [entries,setEntries]=useState<QuestionHistoryItem[]>([])
  const [historyCursor,setHistoryCursor]=useState<{at:string;job:string}>()
  const [attachedReport,setAttachedReport]=useState<{ key:string; version:ScopedPublishedReportVersion }>()
  const decisions = useWeeklyDecisions()
  const review = params.get('review')
  const [reportDraft, setReportDraft] = useState<{ id: string; text: string }>()
  useEffect(() => setReportDraft(undefined), [review, key])
  const [proposal, setProposal] = useState<import('../decisions/weekly').Decision>()
  useEffect(() => { setProposal(undefined) }, [contextKey, readSuspended])
  const [reveal, setReveal] = useState<{ job: string; start: number; step: number; interval?: number }>()
  const [statuses,setStatuses]=useState<Record<string,QuestionStatusView>>({})
  const result = reveal && statuses[reveal.job]
  useEffect(() => {
    if (!reveal || result?.answer?.answer_status !== 'answered') return
    if (!reveal.interval) {
      const now = performance.now()
      const interval = Math.max(220, (reveal.start + 5000 - now) / 4)
      setReveal({ ...reveal, start: now, interval })
      return
    }
    const delay = reveal.start + (reveal.step + 1) * reveal.interval - performance.now()
    const timer = window.setTimeout(() => setReveal(current => current !== reveal ? current :
      current.step === 3 ? undefined : { ...current, step: current.step + 1 }), Math.max(0, delay))
    return () => window.clearTimeout(timer)
  }, [reveal, result?.answer?.answer_status])
  const presenting = result?.answer?.answer_status === 'answered' && reveal
  const [statusFailures,setStatusFailures]=useState<string[]>([])
  const [questionDocument,setQuestionDocument]=useState<string>()
  const [document,setDocument]=useState<DocumentStatusView>()
  const [feedback,setFeedback]=useState('')
  const [notice,setNotice]=useState('')
  const [busy,setBusy]=useState(false)
  const [adopted,setAdopted]=useState(false)
  const [reload,setReload]=useState(0)
  const [historyOpen,setHistoryOpen]=useState(false)
  const [pinBlocked,setPinBlocked]=useState(false)
  const [retryableNotice,setRetryableNotice]=useState(false)
  const historyTrigger=useRef<HTMLButtonElement>(null)
  const historyOverlay=useRef<HTMLDivElement>(null)
  const previousHistoryOpen=useRef(false)
  const contextKeyRef=useRef(contextKey)
  const pendingContextNotice=useRef<{key:string;text:string}|null>(null)
  const renderedContextKeyRef=useRef(renderedContextKey)
  contextKeyRef.current=contextKey
  renderedContextKeyRef.current=renderedContextKey
  const heading=useRef<HTMLHeadingElement>(null)
  const panelTitle=useRef<HTMLHeadingElement>(null)
  const lifetime=useRef<AbortController|null>(null)
  const previousMode=useRef<AssistantPanelMode>(mode)
  const appliedMeasure=useRef<string|null>(null)
  const conversation=params.get('conversation')
  const documentJob=params.get('document')
  const contextMeasure=conversation?null:params.get('measure')
  const selectedEntry=entries.find(item=>item.conversationId===conversation)
  const active = proposal && proposal.entry.jobId === selectedEntry?.jobId &&
    !decisions.items.some(d=>d.entry.jobId===proposal.entry.jobId) ? proposal : undefined
  const {showPreview} = useAssistantPanel()
  useEffect(() => {
    showPreview?.(active && key && !readSuspended ? {access:key,item:active} : undefined)
    return () => showPreview?.()
  }, [active, key, readSuspended, showPreview])
  async function confirmProposal() {
    if (!active || busy || readSuspended || !lifetime.current) return
    const signal = lifetime.current.signal
    setBusy(true)
    setNotice('در حال ثبت تصمیم…')
    try {
      const {jobId, conversationId, acceptance} = active.entry
      await decisions.request(signal, {jobId,conversationId,acceptance,confirmed:true,previewScene:active.previewScene})
      if (!signal.aborted) { setProposal(undefined); setNotice('') }
    } catch {
      if (!signal.aborted) setNotice('ثبت تصمیم تأیید نشد. آخرین پیشنهاد را بررسی کنید و دوباره تلاش کنید.')
    } finally { if (!signal.aborted) setBusy(false) }
  }
  const context=session?questionContext(session.dashboard,selectedEntry,{conversation,scope:params.get('scope'),snapshot:params.get('snapshot')}):null
  const reportRef=selectedEntry?.reportVersionRef??(!conversation?params.get('reportVersion'):null)
  const reportSelection=selectedEntry?.reportSelectedText??(!conversation?params.get('reportSelection'):null)
  const reportKey=JSON.stringify([reportRef,context?.scopeId,context?.snapshotId,key])
  const report=attachedReport?.key===reportKey?attachedReport.version:undefined
  const contextInvalid=Boolean(session&&!context)
  const contextHistorical=Boolean(context&&session&&context.snapshotId!==session.dashboard.snapshotId)
  const documentSelected=Boolean(questionDocument&&questionDocument===documentJob)
  const canReferenceDocument=Boolean(document?.state==='succeeded'&&context&&session&&
    context.scopeId===session.dashboard.scopeId&&!contextHistorical)

  useEffect(()=>{
    if(renderedContextKey===contextKey)return
    setDraftState({key:contextKey,value:initialDraft})
    setAttachmentState({key:contextKey,value:[]})
    setQuestionDocument(undefined);setDocument(undefined);setFeedback('')
    if(pendingContextNotice.current?.key===contextKey){
      setNotice(pendingContextNotice.current.text);setRetryableNotice(true);pendingContextNotice.current=null
    }else{setNotice('');setRetryableNotice(false)}
    setAdopted(false);setHistoryOpen(false)
    setRenderedContextKey(contextKey)
  },[contextKey,initialDraft,renderedContextKey])

  useEffect(()=>{
    if(historyOpen) (historyOverlay.current?.querySelector('button')??historyOverlay.current)?.focus({preventScroll:true})
    else if(previousHistoryOpen.current) historyTrigger.current?.focus({preventScroll:true})
    previousHistoryOpen.current=historyOpen
  },[historyOpen])

  useEffect(()=>{if(readSuspended)setHistoryOpen(false)},[readSuspended])

  useEffect(()=>{
    if(readSuspended){
      lifetime.current?.abort();lifetime.current=null
      setSession(undefined);setEntries([]);setStatuses({});setStatusFailures([]);setAttachedReport(undefined)
      setHistoryCursor(undefined);setDocument(undefined);setNotice('')
      setRetryableNotice(false);setBusy(false)
      return
    }
    const controller=new AbortController()
    lifetime.current=controller
    setSession(undefined);setEntries([]);setStatuses({});setStatusFailures([]);setAttachedReport(undefined)
    setHistoryCursor(undefined);setDocument(undefined);setNotice('');setRetryableNotice(false)
    if(!key)return ()=>controller.abort()
    void assistantSession(key,controller.signal).then(async s=>{
      controller.signal.throwIfAborted()
      setSession(s)
      const [history]=await Promise.allSettled([questionHistory(s,controller.signal)])
      controller.signal.throwIfAborted()
      if(history.status==='fulfilled'){
        const page=history.value
        setEntries([...page.items]);setHistoryCursor(page.nextBeforeCreatedAt&&page.nextBeforeJobId?
          {at:page.nextBeforeCreatedAt,job:page.nextBeforeJobId}:undefined)
      }
      if(history.status==='rejected'){
        setNotice('تاریخچه در دسترس نیست؛ دوباره تلاش کنید.')
        setRetryableNotice(true)
      }
    }).catch(()=>{if(!controller.signal.aborted){setSession(undefined);setEntries([]);setAttachedReport(undefined);setNotice('نشست دستیار در دسترس نیست.');setRetryableNotice(true)}})
    return ()=>{controller.abort();lifetime.current=null}
  },[key,reload,readSuspended])

  useEffect(()=>{
    if(contextMeasure&&appliedMeasure.current!==contextMeasure){
      setDraft('لطفاً شاخص '+contextMeasure+' را تحلیل کنید.')
      appliedMeasure.current=contextMeasure
    }else if(!contextMeasure)appliedMeasure.current=null
  },[contextMeasure])

  useEffect(()=>{
    setAttachedReport(undefined)
    if(readSuspended||!session||!reportRef||!context)return
    const controller=new AbortController()
    void readReportDirectory(session,controller.signal).then(versions=>{
      const match=versions.find(item=>item.versionRef===reportRef&&item.scopeId===context.scopeId&&item.snapshotId===context.snapshotId)
      if(controller.signal.aborted)return
      if(match)setAttachedReport({key:reportKey,version:match})
      else{setNotice('نسخهٔ پیوست‌شده در محدودهٔ مجاز موجود نیست.');setRetryableNotice(true)}
    }).catch(()=>{if(!controller.signal.aborted){setNotice('نسخهٔ پیوست‌شده در دسترس نیست.');setRetryableNotice(true)}})
    return ()=>controller.abort()
  },[readSuspended,session,reportRef,reportKey])

  useEffect(()=>{
    if(readSuspended||!session)return
    const controller=new AbortController()
    const active=entries.filter(item=>item.conversationId===conversation||pending(statuses[item.jobId]?.state??''))
    // Keep observing a known active job when the manager selects another conversation.
    const deadline = AbortSignal.timeout(300_000)
    let index=0
    async function worker(){
      while(index<active.length&&!controller.signal.aborted){
        const item=active[index++]
        try{
          const outcome = await pollJob(signal => questionStatus(session!, item, signal),
            result => setStatuses(current => ({ ...current, [item.jobId]: result })), controller.signal, deadline)
          if (outcome === 'expired' && !controller.signal.aborted)
            setStatusFailures(current => [...current, item.jobId])
          else if (!controller.signal.aborted)
            setStatusFailures(current=>current.filter(id=>id!==item.jobId))
        }catch{if(!controller.signal.aborted)setStatusFailures(current=>[...current,item.jobId])}
      }
    }
    void Promise.all(Array.from({length:Math.min(4,active.length)},()=>worker()))
    return ()=>controller.abort()
  },[readSuspended,session,conversation,entries])

  useEffect(()=>{
    setDocument(undefined);setAdopted(false)
    if(readSuspended||!session||!documentJob)return
    const controller=new AbortController()
    void pollJob<DocumentStatusView>(signal => documentStatus(documentJob, signal), result => setDocument(result), controller.signal)
      .then(outcome => {
        if (outcome === 'expired' && !controller.signal.aborted){
          setNotice('مهلت پیگیری وضعیت سند پایان یافت؛ پردازش سرور ممکن است ادامه داشته باشد.')
          setRetryableNotice(true)
        }
      }).catch(() => {
        if (!controller.signal.aborted){setNotice('وضعیت تحلیل سند در دسترس نیست.');setRetryableNotice(true)}
      })
    return ()=>controller.abort()
  },[readSuspended,session,documentJob])

  function updateParams(update:(next:URLSearchParams)=>void){
    const next=new URLSearchParams(params);update(next);onParamsChange(next)
  }
  function showHistoryRecovery(targetKey:string,message:string){
    if(contextKeyRef.current===targetKey&&renderedContextKeyRef.current===targetKey){
      setNotice(message);setRetryableNotice(true)
    }else pendingContextNotice.current={key:targetKey,text:message}
  }
  function newChat(){
    setDraft('');setAttachments([]);setNotice('');setRetryableNotice(false);setDocument(undefined);setQuestionDocument(undefined)
    setHistoryOpen(false)
    onParamsChange(new URLSearchParams())
    heading.current?.focus()
  }
  async function currentSession(signal:AbortSignal){
    if(!key)throw new Error('Missing session')
    return assistantSession(key,signal)
  }
  async function moreHistory(){
    if(readSuspended||!session||!historyCursor||!lifetime.current)return
    try{
      const next=await questionHistory(session,lifetime.current.signal,historyCursor)
      setEntries(current=>[...current,...next.items.filter(item=>!current.some(old=>old.jobId===item.jobId))])
      setHistoryCursor(next.nextBeforeCreatedAt&&next.nextBeforeJobId?{at:next.nextBeforeCreatedAt,job:next.nextBeforeJobId}:undefined)
    }catch{setNotice('بارگیری ادامهٔ تاریخچه انجام نشد.');setRetryableNotice(true)}
  }
  async function retryQuestionStatus(item:QuestionHistoryItem){
    if(readSuspended||!session||!lifetime.current)return
    const signal=lifetime.current.signal
    setStatusFailures(current=>current.filter(id=>id!==item.jobId))
    try{
      const outcome=await pollJob(signal=>questionStatus(session,item,signal),
        value=>setStatuses(current=>({...current,[item.jobId]:value})),signal)
      if(outcome==='expired'&&!signal.aborted)setStatusFailures(current=>[...current,item.jobId])
    }catch{if(!signal.aborted)setStatusFailures(current=>[...current,item.jobId])}
  }
  async function send(text:string,files:readonly LuminousChatAttachment[]){
    if(readSuspended||contextTransitioning||busy||!text.trim()||text.length>4000||!context||!lifetime.current||
      (reportRef&&!report))return
    if (review) {
      if (text.trim().length > 1200) { setNotice('گزارش باید حداکثر ۱۲۰۰ نویسه باشد.'); return }
      setReportDraft({ id: review, text: text.trim() })
      setDraft(''); setNotice('')
      return
    }
    const requestContextKey=contextKey
    if(documentSelected&&(!canReferenceDocument||files.length)){
      setNotice('ارجاع به سند برای این پرسش در دسترس نیست. ارجاع را بردارید یا محدودهٔ مجاز را انتخاب کنید.')
      return
    }
    const signal=lifetime.current.signal
    setBusy(true);setNotice('');setRetryableNotice(false)
    try{
      const s=await currentSession(signal)
      if(signal.aborted||contextKeyRef.current!==requestContextKey)return
      if (requestsDecisionCard(text)) {
        if (!selectedEntry || files.length || documentSelected || reportRef || contextHistorical ||
            context.scopeId !== 'ORG' || selectedEntry.snapshotId !== s.dashboard.snapshotId ||
            !statuses[selectedEntry.jobId]?.answer?.definition_used_fa?.startsWith('{"tool":"recommend"')) {
          setNotice('برای ثبت تصمیم، ابتدا در همین گفت‌وگو پیشنهاد مدیر ارشد را دریافت کنید.')
          return
        }
        try {
          if (decisions.items.some(d=>d.entry.jobId===selectedEntry.jobId)) {
            setNotice('این پیشنهاد قبلاً ثبت شده است.')
            return
          }
          const preview=await decisions.request(signal, {jobId:selectedEntry.jobId, conversationId:selectedEntry.conversationId,
            acceptance:text.trim(), confirmed:false})
          if (preview && !signal.aborted && contextKeyRef.current === requestContextKey) {
            setProposal(preview)
            setDraft('')
          }
        } catch {
          if (!signal.aborted) setNotice('پیشنهاد در دسترس نیست. آخرین پاسخ گفت‌وگو را بررسی کنید.')
        }
        return
      }
      if(files.length){
        if(contextHistorical||context.scopeId!==s.dashboard.scopeId||files.length!==1||!files[0].file)
          throw new Error('A current report and one file are required')
        const documentReport=report??(await readReportDirectory(s,signal)).find(item=>
          item.scopeId===s.dashboard.scopeId&&item.snapshotId===s.dashboard.snapshotId)
        if(!documentReport||documentReport.snapshotId!==s.dashboard.snapshotId){
          setNotice('برای تحلیل سند، گزارش منتشرشدهٔ جاری در دسترس نیست.');return
        }
        const validated=await reportVersion(s,documentReport,signal)
        if(signal.aborted||contextKeyRef.current!==requestContextKey)return
        const issue=documentAttachmentIssue([files[0].file])
        if(issue){setNotice(issue);return}
        const result=await uploadDocument(s,validated.version,files[0].file,text,signal)
        if(!result.jobId){setNotice('فایل برای تحلیل پذیرفته نشد: '+result.parseStatus);return}
        signal.throwIfAborted()
        if(contextKeyRef.current!==requestContextKey)return
        setNotice('سند پذیرفته شد و در صف تحلیل قرار گرفت.')
        updateParams(next=>next.set('document',result.jobId!))
      }else{
        const id=conversation??crypto.randomUUID(),questionId=crypto.randomUUID()
        const documentJobId=documentSelected?questionDocument:null
        const admitted=await submitQuestion(s,{questionId,conversationId:id,text:text.trim(),
          scopeId:context.scopeId,resource:reportRef||documentJobId||contextMeasure||contextHistorical?'metrics':selectedEntry?.resource??null,
          mode:!documentJobId&&contextMeasure?'registered':null,measure:documentJobId?null:contextMeasure,
          expectedSnapshotId:s.dashboard.snapshotId,
          expectedHistoricalSnapshotId:contextHistorical?context.snapshotId:null,
          chartIntent:!documentJobId&&contextMeasure?{type:'line',measureRef:contextMeasure}:null,documentJobId,
          reportVersionRef:reportRef,reportSelectedText:reportSelection},signal)
        // Admission is authoritative even when a subsequent history request fails.
        // Never manufacture a server timestamp or silently submit the same question twice.
        signal.throwIfAborted()
        if(contextKeyRef.current!==requestContextKey)return
        setReveal({ job: admitted.jobId, start: performance.now(), step: 0 })
        // The conversation status is the user-facing acknowledgment; the job ID stays internal.
        setDraft('');setAttachments([]);setQuestionDocument(undefined)
        const nextParams=new URLSearchParams(params)
        nextParams.set('conversation',id);nextParams.set('snapshot',context.snapshotId)
        nextParams.set('scope',context.scopeId);nextParams.delete('document');nextParams.delete('measure')
        nextParams.delete('reportVersion');nextParams.delete('reportSelection')
        const admittedContextKey=nextParams.toString()
        onParamsChange(nextParams)
        try {
          const page=await questionHistory(s,signal)
          signal.throwIfAborted()
          if(contextKeyRef.current!==requestContextKey&&contextKeyRef.current!==admittedContextKey)return
          setEntries(current=>[...page.items,...current.filter(old=>!page.items.some(item=>item.jobId===old.jobId))])
          setHistoryCursor(page.nextBeforeCreatedAt&&page.nextBeforeJobId?
            {at:page.nextBeforeCreatedAt,job:page.nextBeforeJobId}:undefined)
          if(!page.items.some(item=>item.jobId===admitted.jobId))
            showHistoryRecovery(admittedContextKey,'درخواست پذیرفته شد؛ برای مشاهدهٔ نتیجه تاریخچه را دوباره بارگیری کنید.')
        } catch {
          if(!signal.aborted&&(contextKeyRef.current===requestContextKey||contextKeyRef.current===admittedContextKey))
            showHistoryRecovery(admittedContextKey,'درخواست پذیرفته شد؛ بازیابی تاریخچه ناموفق بود. دوباره بارگیری کنید.')
        }
      }
      setDraft('');setAttachments([])
    }catch(error){if(!signal.aborted&&contextKeyRef.current===requestContextKey)setNotice(error instanceof ProductHttpError&&error.status===409?
      'نسخهٔ انتخاب‌شده دیگر معتبر نیست. دادهٔ دیگری جایگزین نشده است؛ از داشبورد دوباره انتخاب کنید.':
      error instanceof ProductHttpError && error.status === 400 ?
      'پرسش یا بازهٔ زمانی معتبر نیست. متن پرسش و ترتیب تاریخ‌ها را بررسی کنید.' :
      'سرویس موقتاً پاسخ نداد. کمی بعد دوباره تلاش کنید.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  async function changeDocument(action:'revise'|'adopt'){
    if(readSuspended||contextTransitioning||!documentJob||!document?.result||!lifetime.current||busy)return
    const requestContextKey=contextKey
    const signal=lifetime.current.signal
    setBusy(true);setNotice('')
    try{
      const s=await currentSession(signal)
      if(signal.aborted||contextKeyRef.current!==requestContextKey)return
      if(action==='revise'){
        const result=await reviseDocument(s,documentJob,feedback,signal)
        if(signal.aborted||contextKeyRef.current!==requestContextKey)return
        if(!result.jobId){setNotice('درخواست اصلاح پذیرفته نشد.');return}
        updateParams(next=>next.set('document',result.jobId!));setFeedback('')
      }else if(document.result.draft){
        await adoptDocument(s,documentJob,document.result.draft.id,signal)
        if(signal.aborted||contextKeyRef.current!==requestContextKey)return
        setAdopted(true);setNotice('پیشنهاد برای بررسی در کارتابل ثبت شد؛ تصمیم هنوز تأیید نشده است.')
      }
    }catch{if(!signal.aborted&&contextKeyRef.current===requestContextKey)setNotice('ثبت تغییر سند انجام نشد.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  const conversations=new Map<string,string>()
  for(const item of entries)if(!conversations.has(item.conversationId))conversations.set(item.conversationId,item.text)
  const messages:ConversationMessage[]=[]
  for(const item of entries.filter(item=>item.conversationId===conversation).reverse()){
    messages.push({id:item.jobId,author:'manager',time:clock.format(new Date(item.createdAt)),blocks:[{kind:'paragraph',text:item.text}]})
    const state=statuses[item.jobId]
    if (presenting && presenting.job === item.jobId && state?.answer) {
      const blocks = weeklyBlocks(state.answer)
      const portion = blocks ? blocks.slice(0, presenting.step) :
        [{ kind: 'paragraph' as const, text: state.answer.answer_fa.split(/\s+/u)
          .slice(0, Math.floor(state.answer.answer_fa.split(/\s+/u).length * presenting.step / 4)).join(' ') }]
      messages.push({ id: item.jobId + '/answer', author: 'assistant', blocks: portion,
        presentation: <p role="status">تحلیل آماده است · نمایش تدریجی پاسخ {['۱','۲','۳','۴'][presenting.step]} از ۴</p> })
      continue
    }
    messages.push({id:item.jobId+'/answer',author:'assistant',blocks:weeklyBlocks(state?.answer)??[{kind:'paragraph',
      text:state?.answer?.answer_fa??(state?.state==='failed'&&state.failureCode&&failureLabels[state.failureCode]
        ?failureLabels[state.failureCode]:statusFailures.includes(item.jobId)?'وضعیت پاسخ در دسترس نیست؛ برای پیگیری دوباره گفت‌وگو را باز کنید.':statusLabels[state?.state??'ready']??'وضعیت نامشخص')}],
      presentation:state?.answer?<AnswerDetail status={state}/>:statusFailures.includes(item.jobId)?
        <Button size="small" onClick={()=>void retryQuestionStatus(item)}>تلاش دوباره برای پیگیری پاسخ</Button>:undefined})
    const decision = decisions.items.find(d => d.entry.jobId === item.jobId && d.entry.conversationId === conversation)
    if (decision && decisions.manager && state?.answer) {
      messages.push({id:item.jobId+'/accept',author:'manager',blocks:[{kind:'paragraph',text:decision.entry.acceptance}]})
      messages.push({id:item.jobId+'/decision',author:'assistant',blocks:[{kind:'heading',text:decision.entry.confirmedAt ? 'تصمیم تأیید و ثبت شد' : 'تصمیم ثبت‌شدهٔ قبلی'}],
        presentation:<WeeklyDecision item={decision} close={onClose}/>})
    }
  }
  if (active) messages.push({id:active.entry.jobId+'/intent',author:'manager',
    blocks:[{kind:'paragraph',text:active.entry.acceptance}]})
  const transcript = useRef<HTMLDivElement>(null)
  const latest = messages.at(-1)?.id
  const latestState = latest && statuses[latest.split('/')[0]]?.state
  useEffect(() => {
    const body = transcript.current
    const reply = body?.querySelector('.didrah-assistant-message:last-child')
    if (body && reply && (latest?.endsWith('/decision') || latest?.endsWith('/intent') || latestState === undefined || body.scrollHeight - body.scrollTop - body.clientHeight < 80 ||
      reply.getBoundingClientRect().top < body.getBoundingClientRect().bottom)) body.scrollTop += reply.getBoundingClientRect().top - body.getBoundingClientRect().top - 12
  }, [latest, latestState, Boolean(presenting)])
  const processing=busy||Boolean(presenting)||Object.values(statuses).some(item=>pending(item.state))||Boolean(document&&pending(document.state))
  const contextTransitioning=renderedContextKey!==contextKey
  const currentConversationReady=entries.some(item=>item.conversationId===conversation&&statuses[item.jobId]?.state==='succeeded')
  const activity:AssistantActivity=readSuspended?'idle':processing?'processing':currentConversationReady||document?.state==='succeeded'?'ready':'idle'
  useEffect(()=>onActivityChange(activity),[activity,onActivityChange])
  useEffect(()=>{
    if(mode!=='closed'&&previousMode.current==='closed')panelTitle.current?.focus({preventScroll:true})
    previousMode.current=mode
  },[mode])
  useEffect(()=>{
    if(mode!=='closed')panelTitle.current?.focus({preventScroll:true})
  },[])

  return <div className="didrah-assistant" data-mode={mode} aria-busy={readSuspended||contextTransitioning||undefined}>
    <header className="didrah-assistant-panel-header" onPointerDown={onHeaderPointerDown}
      onPointerMove={onHeaderPointerMove} onPointerUp={onHeaderPointerUp} onPointerCancel={onHeaderPointerUp}>
      <div className="didrah-assistant-header-actions" aria-label="گفت‌وگو">
        <Button ref={historyTrigger} type="text" icon={<HistoryOutlined aria-hidden />} aria-label="نمایش تاریخچهٔ گفت‌وگوها"
          disabled={readSuspended||contextTransitioning} aria-expanded={historyOpen} aria-controls="didrah-assistant-history"
          onClick={()=>setHistoryOpen(open=>!open)} />
        <Button type="text" icon={<PlusOutlined aria-hidden />} aria-label="گفت‌وگوی جدید"
          disabled={readSuspended||contextTransitioning} onClick={newChat} />
      </div>
      <h1 ref={panelTitle} className="didrah-assistant-panel-title" tabIndex={-1}>دستیار دیدراه</h1>
      <div className="didrah-assistant-header-actions" aria-label="وضعیت پنل">
        <Button type="text" icon={pinned?<PushpinFilled aria-hidden />:<PushpinOutlined aria-hidden />}
          aria-label={pinned?'برداشتن پین':'پین کردن پنل'} aria-pressed={pinned}
          onClick={()=>setPinBlocked(!onTogglePin())} />
        <Button type="text" icon={mode==='modal'?<ShrinkOutlined aria-hidden />:<ArrowsAltOutlined aria-hidden />}
          aria-label={mode==='modal'?'بازگشت از بزرگ‌نمایی':'بزرگ‌نمایی پنل'} aria-pressed={mode==='modal'}
          data-assistant-maximize onClick={onToggleMaximize} />
        <Button type="text" icon={<CloseOutlined aria-hidden />} aria-label="بستن دستیار" onClick={onClose} />
      </div>
    </header>
    <button className="didrah-assistant-resize-handle" type="button" role="separator" aria-orientation="vertical"
      aria-label="تغییر اندازهٔ پنل دستیار" aria-valuemin={320} aria-valuemax={Math.max(320, window.innerWidth-32)}
      aria-valuenow={Math.round(width)} aria-valuetext={`${Math.round(width)} پیکسل`}
      tabIndex={0} onPointerDown={onResizePointerDown} onPointerMove={onResizePointerMove}
      onPointerUp={onResizePointerUp} onPointerCancel={onResizePointerUp} onKeyDown={onResizeKeyDown} />
    {readSuspended||contextTransitioning ? <div className="didrah-assistant-session-check" role="status" aria-live="polite">
      {readSuspended?'در حال بررسی دوبارهٔ نشست دستیار':'در حال باز کردن گفت‌وگو'}
    </div> : <div className="didrah-assistant-conversation" inert={historyOpen||undefined}>
      <div ref={transcript} className="didrah-assistant-body didrah-scrollbar" tabIndex={0} aria-label="گفت‌وگو با دستیار">
        {review && <SupportReviews key={review} selected={review}
          message={reportDraft?.id === review ? reportDraft.text : undefined}
          clear={() => setReportDraft(current => current === reportDraft ? undefined : current)} />}
        {pinBlocked&&<p className="didrah-assistant-pin-notice" role="status">
          برای پین کردن پنل، عرض پنجره باید برای نمایش هم‌زمان پنل و محتوای اصلی کافی باشد.
        </p>}
        {!review&&!conversation&&<HybridEntry headingRef={heading}/>}
        {conversation&&<ConversationTranscript messages={messages}/>}
        {documentJob&&<section aria-label="تحلیل سند">
          <h2>وضعیت تحلیل سند</h2><p role="status">{statusLabels[document?.state??'ready']??'وضعیت نامشخص'}</p>
          {document?.result&&<><p>{document.result.limitation}</p>
            <details><summary>مرجع و بخش‌های سند</summary><p>{document.result.documentRef}</p>
              {document.result.fragments.map(f=><p key={String(f.ordinal)}>{f.ordinal}: <bdi>{f.sha256}</bdi></p>)}</details>
            {(canReferenceDocument||documentSelected)&&
              <Button disabled={busy||!documentSelected&&attachments.length>0} aria-pressed={documentSelected}
                onClick={()=>setQuestionDocument(selected=>selected===documentJob?undefined:documentJob)}>
                {documentSelected?'حذف ارجاع از پرسش':'ارجاع به این سند در پرسش بعدی'}
              </Button>}
            {document.result.draft&&<><h3>پیشنهاد تصمیم</h3><p>{document.result.draft.action}</p>
              <p>مهلت: {document.result.draft.deadline}</p>
              <Button disabled={busy||adopted} onClick={()=>void changeDocument('adopt')}>ثبت پیشنهاد در کارتابل</Button></>}
            <Input.TextArea aria-label="درخواست اصلاح سند" value={feedback} maxLength={2000} onChange={e=>setFeedback(e.target.value)}/>
            <Button disabled={busy||!feedback.trim()} onClick={()=>void changeDocument('revise')}>درخواست اصلاح</Button></>}
        </section>}
        {notice&&<p role={retryableNotice?'alert':'status'}>{notice}{retryableNotice&&<Button size="small" disabled={busy}
          onClick={()=>{setNotice('');setRetryableNotice(false);setReload(value=>value+1)}}>تلاش دوباره</Button>}</p>}
      </div>
      <div className="didrah-assistant-composer" data-decision-open={Boolean(active)}>
        {contextInvalid&&<p role="alert">مکالمه یا دامنهٔ انتخاب‌شده در تاریخچهٔ مجاز موجود نیست؛ تاریخچه را بارگیری کنید یا گفت‌وگوی جدید بسازید.</p>}
        {contextHistorical&&<p role="status">تحلیل نسخهٔ تاریخی انتخاب‌شده: <bdi>{context?.snapshotId}</bdi>. دادهٔ جاری جایگزین نمی‌شود.</p>}
        {documentSelected&&canReferenceDocument&&<p role="status">سندِ اعتبارسنجی‌شده به پرسش بعدی ارجاع داده می‌شود.</p>}
        {reportRef&&<div className="didrah-assistant-report-attachment" role="group" aria-label="گزارش پیوست‌شده">
          <FileTextOutlined aria-hidden className="didrah-assistant-report-attachment-icon" />
          <div className="didrah-assistant-report-attachment-content">
            <div className="didrah-assistant-report-attachment-title">
              <strong>گزارش صبحگاهی</strong>
              {report?<span>{fullDate(report.dataThrough)} · {report.versionKind==='restated'?'اصلاح‌شده':'اولیه'}</span>
                :<span role="status">در حال بررسی نسخه</span>}
            </div>
            {report&&reportSelection&&<details className="didrah-assistant-report-selection">
              <summary title={reportSelection}>{reportSelection}</summary>
              <p>{reportSelection}</p>
            </details>}
          </div>
          <Button type="text" size="small" icon={<CloseOutlined aria-hidden />}
            aria-label={conversation?'گفت‌وگوی جدید بدون گزارش':'حذف پیوست گزارش'} disabled={busy}
            onClick={()=>{if(conversation)newChat();else updateParams(next=>{
              next.delete('reportVersion');next.delete('reportSelection');next.delete('scope');next.delete('snapshot')
            })}} />
        </div>}
        <DecisionComposer activeDecision={active ? {id:active.entry.jobId,status:'proposed',data:weeklyCard(active)} : undefined}
          cardDensity={width < 700 ? 'compact' : 'regular'} reviewNotice={humanControl}
          onConfirm={busy ? undefined : ()=>void confirmProposal()}
          onReject={busy ? undefined : ()=>{setProposal(undefined);setNotice('پیشنهاد کنار گذاشته شد.')}}
          onRevise={busy ? undefined : ()=>{setProposal(undefined);setDraft('پیشنهاد را با این تغییر بازبینی کن: ');setNotice('برای اصلاح، درخواست تازه‌ای بنویسید.')}}
          composer={{value:draft,attachments,onChange:setDraft,processing,
          submissionDisabled:!session||contextInvalid||Boolean(reportRef&&!report)||!draft.trim()||draft.length>4000,
          onSubmit:(text,files)=>void send(text,files),
          accept:documentAccept,
          onFilesSelected:!review&&!documentSelected&&session&&context&&!contextHistorical&&context.scopeId===session.dashboard.scopeId&&(!reportRef||report)?
            files=>{
              const issue=documentAttachmentIssue(files)
              if(issue){setNotice(issue);return}
              setNotice('');setRetryableNotice(false);setAttachments(files.map(file=>({id:crypto.randomUUID(),name:file.name,file})))
            }:undefined,
          onRemoveAttachment:id=>setAttachments(current=>current.filter(file=>file.id!==id))}}/>
        {review && <p>گزارش را بنویسید. وضعیت فقط با تأیید شما ثبت می‌شود. برای خروج، گفت‌وگوی جدید را انتخاب کنید.</p>}
        {!review && !active && <p>برای تحلیل سند از گزارش منتشرشدهٔ جاری استفاده می‌شود. فرمت‌های مجاز Markdown و CSV هستند. پاسخ‌های پردازش‌نشده به‌صورت نتیجهٔ نهایی نمایش داده نمی‌شوند.</p>}
      </div>
    </div>}
    <div ref={historyOverlay} id="didrah-assistant-history" className="didrah-assistant-history-overlay"
      role="region" aria-label="تاریخچهٔ گفت‌وگوها" tabIndex={-1}
      hidden={!historyOpen||readSuspended||contextTransitioning}
      onKeyDown={event=>{if(event.key==='Escape'){event.preventDefault();event.stopPropagation();setHistoryOpen(false)}}}>
      <Button className="didrah-assistant-history-close" type="text" icon={<CloseOutlined aria-hidden />}
        aria-label="بستن تاریخچه" title="بستن تاریخچه" onClick={()=>setHistoryOpen(false)} />
      <NavigationHistorySidebar groups={[{id:'history',label:'گفت‌وگوها',items:[...conversations].map(([id,title])=>({id,title}))}]}
        activeItemId={conversation} onNewChat={newChat} onSelect={id=>{
          const entry=entries.find(item=>item.conversationId===id)
          if(!entry)return
          setDraft('');setAttachments([]);setNotice('');setRetryableNotice(false);setHistoryOpen(false)
          updateParams(next=>{next.delete('review');next.set('conversation',id);next.set('snapshot',entry.snapshotId);next.set('scope',entry.scopeId);
            next.delete('measure');next.delete('date');next.delete('document');next.delete('reportVersion');next.delete('reportSelection')})
        }}/>
      {historyCursor && <Button type="text" className="older-history" onClick={()=>void moreHistory()}>نمایش تاریخچهٔ قبلی</Button>}
    </div>
  </div>
}
