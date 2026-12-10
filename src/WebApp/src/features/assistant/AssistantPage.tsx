import { Button, Select, Input } from 'antd'
import { useEffect, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { DecisionComposer } from '../../shared/design-system/patterns/DecisionComposer'
import { NavigationHistorySidebar } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import type { LuminousChatAttachment } from '../../shared/design-system/patterns/LuminousChatComposer'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import type { QuestionHistoryItem, QuestionStatusView, ScopedPublishedReportVersion, ReportVersionView,
  DocumentStatusView } from '../../shared/api/account-contract'
import { ProductCharts } from '../../shared/visualization/charts/ProductCharts'
import { HybridEntry } from './HybridEntry'
import { ConversationTranscript } from './ConversationTranscript'
import type { ConversationMessage } from './ConversationTranscript'
import type { MorningBriefReport } from './MorningBrief'
import { assistantSession, questionHistory, reportVersions, reportVersion, submitQuestion, questionStatus, uploadDocument,
  documentStatus, reviseDocument, adoptDocument, pollJob } from './assistant-backend-api'
import type { AssistantSession } from './assistant-backend-api'
import './assistant.css'

const suggestedQuestions = ['کدام شاخص‌ها از هدف این هفته فاصله دارند؟','کدام سفارش‌ها بیشتر از حد انتظار تأخیر داشته‌اند؟',
  'کدام اقدام‌های باز به پیگیری من نیاز دارند؟']
const statusLabels:Record<string,string>={ready:'در صف پردازش',leased:'در حال پردازش',failed:'پردازش ناموفق بود',blocked:'پردازش متوقف شده',
  succeeded:'پاسخ آماده است'}
const clock = new Intl.DateTimeFormat('en-GB',{hour:'2-digit',minute:'2-digit',timeZone:'Asia/Tehran'})
function brief(view:ReportVersionView|undefined):MorningBriefReport|undefined {
  const content=view?.presentation.content
  if(!view||!content||!('report_day' in content))return undefined
  return {date:view.version.publishedAt,scope:view.version.scopeId,
    health:{tone:'success',label:'گزارش منتشرشده',summary:content.text_fa},
    findings:content.items.map(item=>({title:item.title_fa??item.kpi_id,detail:[
      item.value===null?'مقدار در دسترس نیست':String(item.value),
      ...item.causes.flatMap(c=>c.text_fa?[c.text_fa]:[]),item.escalation_history_fa].filter(Boolean).join(' · '),
      owner:item.owner_manager_id})),
    decisions:content.items.filter(item=>item.decision_card).map(item=>({title:item.title_fa??item.kpi_id,
      detail:'پیشنهاد ثبت‌شده در گزارش؛ برای بررسی و پذیرش به کارتابل مراجعه کنید.'})),
    followUps:(content.decision_followups??[]).map(item=>({title:item.decision_id??item.kpi_id??'پیگیری',
      detail:item.detail_fa??item.effect_direction??'وضعیت نامشخص'})),
    dataLimitations:content.data_issues.map(item=>item.detail_fa??[item.source,item.type].filter(Boolean).join(' · '))}
}
function AnswerDetail({status}:{status:QuestionStatusView}) {
  const answer=status.answer
  return <>{answer?.definition_used_fa&&<p>{answer.definition_used_fa}</p>}
    {answer?.rows&&answer.rows.length>0&&<details><summary>داده‌های مجاز پاسخ</summary>
      <pre style={{whiteSpace:'pre-wrap',overflowWrap:'anywhere'}}>{JSON.stringify(answer.rows,null,2)}</pre></details>}
    {status.presentation&&<ProductCharts charts={status.presentation.charts} unavailable={status.presentation.unavailableCharts}/>}
  </>
}

export function AssistantPage() {
  const {dashboardAccessKey:key}=usePresentationContext()
  const [params,setParams]=useSearchParams()
  const [draft,setDraft]=useState(()=>params.get('measure')?'لطفاً شاخص '+params.get('measure')+' را تحلیل کنید.':'')
  const [session,setSession]=useState<AssistantSession>()
  const [entries,setEntries]=useState<QuestionHistoryItem[]>([])
  const [historyCursor,setHistoryCursor]=useState<{at:string;job:string}>()
  const [reports,setReports]=useState<ScopedPublishedReportVersion[]>([])
  const [reportCursor,setReportCursor]=useState<string>()
  const [reportRef,setReportRef]=useState<string>()
  const [report,setReport]=useState<ReportVersionView>()
  const [statuses,setStatuses]=useState<Record<string,QuestionStatusView>>({})
  const [statusFailures,setStatusFailures]=useState<string[]>([])
  const [attachments,setAttachments]=useState<LuminousChatAttachment[]>([])
  const [document,setDocument]=useState<DocumentStatusView>()
  const [feedback,setFeedback]=useState('')
  const [notice,setNotice]=useState('')
  const [busy,setBusy]=useState(false)
  const [adopted,setAdopted]=useState(false)
  const [reload,setReload]=useState(0)
  const heading=useRef<HTMLHeadingElement>(null)
  const lifetime=useRef<AbortController|null>(null)
  const conversation=params.get('conversation')
  const documentJob=params.get('document')
  const briefOpen=params.get('view')==='morning-brief'
  const contextMeasure=params.get('measure')
  const contextSnapshot=params.get('snapshot')
  const contextMismatch=Boolean(contextSnapshot&&session&&contextSnapshot!==session.dashboard.snapshotId)

  useEffect(()=>{
    const controller=new AbortController()
    lifetime.current=controller
    if(!key)return ()=>controller.abort()
    void assistantSession(key,controller.signal).then(async s=>{
      const [history,versions]=await Promise.all([questionHistory(s,controller.signal),reportVersions(s,controller.signal)])
      controller.signal.throwIfAborted()
      setSession(s);setEntries([...history.items]);setHistoryCursor(history.nextBeforeCreatedAt&&history.nextBeforeJobId?
        {at:history.nextBeforeCreatedAt,job:history.nextBeforeJobId}:undefined)
      setReports([...versions.items]);setReportCursor(versions.nextBeforeVersionRef??undefined)
      setReportRef(current=>current??versions.items[0]?.versionRef)
    }).catch(()=>{if(!controller.signal.aborted){setSession(undefined);setEntries([]);setReports([]);setNotice('دریافت تاریخچه و گزارش انجام نشد.')}})
    return ()=>{controller.abort();lifetime.current=null}
  },[key,reload])

  const selectedReport=reports.find(item=>item.versionRef===reportRef)
  useEffect(()=>{
    setReport(undefined)
    if(!session||!selectedReport)return
    const controller=new AbortController()
    void reportVersion(session,selectedReport,controller.signal).then(value=>{
      if(!controller.signal.aborted)setReport(value)
    }).catch(()=>{if(!controller.signal.aborted)setNotice('نسخهٔ انتخاب‌شدهٔ گزارش در دسترس نیست.')})
    return ()=>controller.abort()
  },[session,selectedReport])

  useEffect(()=>{
    if(!session||!conversation)return
    const controller=new AbortController()
    const active=entries.filter(item=>item.conversationId===conversation)
    setStatusFailures([])
    // Four bounded polling workers; stop on route change, access change or five-minute deadline.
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
        }catch{if(!controller.signal.aborted)setStatusFailures(current=>[...current,item.jobId])}
      }
    }
    void Promise.all(Array.from({length:Math.min(4,active.length)},()=>worker()))
    return ()=>controller.abort()
  },[session,conversation,entries])

  useEffect(()=>{
    setDocument(undefined);setAdopted(false)
    if(!session||!documentJob)return
    const controller=new AbortController()
    void pollJob<DocumentStatusView>(signal => documentStatus(documentJob, signal), result => setDocument(result), controller.signal)
      .then(outcome => {
        if (outcome === 'expired' && !controller.signal.aborted)
          setNotice('مهلت پیگیری وضعیت سند پایان یافت؛ پردازش سرور ممکن است ادامه داشته باشد.')
      }).catch(() => {
        if (!controller.signal.aborted) setNotice('وضعیت تحلیل سند در دسترس نیست.')
      })
    return ()=>controller.abort()
  },[session,documentJob])

  function updateParams(update:(next:URLSearchParams)=>void){
    const next=new URLSearchParams(params);update(next);setParams(next)
  }
  function newChat(){
    setDraft('');setAttachments([]);setNotice('');setDocument(undefined)
    setParams(new URLSearchParams())
    heading.current?.focus()
  }
  async function currentSession(signal:AbortSignal){
    if(!key)throw new Error('Missing session')
    return assistantSession(key,signal)
  }
  async function moreHistory(){
    if(!session||!historyCursor||!lifetime.current)return
    try{
      const next=await questionHistory(session,lifetime.current.signal,historyCursor)
      setEntries(current=>[...current,...next.items.filter(item=>!current.some(old=>old.jobId===item.jobId))])
      setHistoryCursor(next.nextBeforeCreatedAt&&next.nextBeforeJobId?{at:next.nextBeforeCreatedAt,job:next.nextBeforeJobId}:undefined)
    }catch{setNotice('بارگیری ادامهٔ تاریخچه انجام نشد.')}
  }
  async function moreReports(){
    if(!session||!reportCursor||!lifetime.current)return
    try{
      const next=await reportVersions(session,lifetime.current.signal,reportCursor)
      setReports(current=>[...current,...next.items.filter(item=>!current.some(old=>old.versionRef===item.versionRef))])
      setReportCursor(next.nextBeforeVersionRef??undefined)
    }catch{setNotice('بارگیری ادامهٔ گزارش‌ها انجام نشد.')}
  }
  async function send(text:string,files:readonly LuminousChatAttachment[]){
    if(busy||!text.trim()||text.length>4000||contextMismatch||!lifetime.current)return
    const signal=lifetime.current.signal
    setBusy(true);setNotice('')
    try{
      const s=await currentSession(signal)
      if(files.length){
        if(files.length!==1||!files[0].file||!report||report.version.snapshotId!==s.dashboard.snapshotId)
          throw new Error('A current report and one file are required')
        const result=await uploadDocument(s,report.version,files[0].file,text,signal)
        if(!result.jobId){setNotice('فایل برای تحلیل پذیرفته نشد: '+result.parseStatus);return}
        updateParams(next=>next.set('document',result.jobId!))
      }else{
        const id=conversation??crypto.randomUUID(),questionId=crypto.randomUUID()
        const admitted=await submitQuestion(s,{questionId,conversationId:id,text:text.trim(),
          scopeId:s.dashboard.scopeId,resource:contextMeasure?'metrics':null,
          mode:contextMeasure?'registered':null,measure:contextMeasure,
          expectedSnapshotId:s.dashboard.snapshotId,chartIntent:contextMeasure?{type:'line',measureRef:contextMeasure}:null},signal)
        // The server owns history and timestamps. Do not invent a successful answer or a publication.
        setNotice('درخواست پذیرفته شد: '+admitted.jobId)
        const page=await questionHistory(s,signal)
        setEntries([...page.items]);setHistoryCursor(page.nextBeforeCreatedAt&&page.nextBeforeJobId?
          {at:page.nextBeforeCreatedAt,job:page.nextBeforeJobId}:undefined)
        updateParams(next=>{next.set('conversation',id);next.delete('document')})
      }
      setDraft('');setAttachments([])
    }catch{if(!signal.aborted)setNotice('درخواست کامل نشد. نشست، محدودهٔ دسترسی و نسخهٔ داده را بررسی کنید.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  async function changeDocument(action:'revise'|'adopt'){
    if(!documentJob||!document?.result||!lifetime.current||busy)return
    const signal=lifetime.current.signal
    setBusy(true);setNotice('')
    try{
      const s=await currentSession(signal)
      if(action==='revise'){
        const result=await reviseDocument(s,documentJob,feedback,signal)
        if(!result.jobId){setNotice('درخواست اصلاح پذیرفته نشد.');return}
        updateParams(next=>next.set('document',result.jobId!));setFeedback('')
      }else if(document.result.draft){
        await adoptDocument(s,documentJob,document.result.draft.id,signal)
        setAdopted(true);setNotice('پیشنهاد برای بررسی در کارتابل ثبت شد؛ تصمیم هنوز تأیید نشده است.')
      }
    }catch{if(!signal.aborted)setNotice('ثبت تغییر سند انجام نشد.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  const conversations=new Map<string,string>()
  for(const item of entries)if(!conversations.has(item.conversationId))conversations.set(item.conversationId,item.text)
  const messages:ConversationMessage[]=[]
  for(const item of entries.filter(item=>item.conversationId===conversation).reverse()){
    messages.push({id:item.jobId,author:'manager',time:clock.format(new Date(item.createdAt)),blocks:[{kind:'paragraph',text:item.text}]})
    const state=statuses[item.jobId]
    messages.push({id:item.jobId+'/answer',author:'assistant',blocks:[{kind:'paragraph',
      text:state?.answer?.answer_fa??(statusFailures.includes(item.jobId)?'وضعیت پاسخ در دسترس نیست؛ برای پیگیری دوباره گفت‌وگو را باز کنید.':statusLabels[state?.state??'ready']??'وضعیت نامشخص')}],
      presentation:state?.answer?<AnswerDetail status={state}/>:undefined})
  }
  const processing=busy
  return <div className="didrah-assistant">
    <div className="didrah-assistant-conversation">
      <div className="didrah-assistant-body didrah-scrollbar" tabIndex={0} aria-label="گزارش و گفت‌وگو">
        <HybridEntry headingRef={heading} briefOpen={briefOpen} brief={brief(report)}
          onToggleBrief={()=>updateParams(next=>briefOpen?next.delete('view'):next.set('view','morning-brief'))}
          questions={suggestedQuestions} onChooseQuestion={setDraft}/>
        {briefOpen&&<section aria-label="نسخه‌های گزارش">
          <Select aria-label="نسخهٔ گزارش" value={reportRef} onChange={setReportRef}
            options={reports.map(item=>({value:item.versionRef,label:item.dataThrough+' · '+item.versionKind}))}/>
          {reportCursor&&<Button onClick={()=>void moreReports()}>گزارش‌های بیشتر</Button>}
          {report&&<><ProductCharts charts={report.presentation.charts} unavailable={report.presentation.unavailableCharts}/>
            <Link to="/">بررسی پیشنهادهای گزارش در کارتابل</Link></>}
        </section>}
        {conversation&&<ConversationTranscript messages={messages}/>}
        {documentJob&&<section aria-label="تحلیل سند">
          <h2>وضعیت تحلیل سند</h2><p role="status">{statusLabels[document?.state??'ready']??'وضعیت نامشخص'}</p>
          {document?.result&&<><p>{document.result.limitation}</p>
            <details><summary>مرجع و بخش‌های سند</summary><p>{document.result.documentRef}</p>
              {document.result.fragments.map(f=><p key={String(f.ordinal)}>{f.ordinal}: <bdi>{f.sha256}</bdi></p>)}</details>
            {document.result.draft&&<><h3>پیشنهاد تصمیم</h3><p>{document.result.draft.action}</p>
              <p>مهلت: {document.result.draft.deadline}</p>
              <Button disabled={busy||adopted} onClick={()=>void changeDocument('adopt')}>ثبت پیشنهاد در کارتابل</Button></>}
            <Input.TextArea aria-label="درخواست اصلاح سند" value={feedback} maxLength={2000} onChange={e=>setFeedback(e.target.value)}/>
            <Button disabled={busy||!feedback.trim()} onClick={()=>void changeDocument('revise')}>درخواست اصلاح</Button></>}
        </section>}
        {historyCursor&&<Button onClick={()=>void moreHistory()}>گفت‌وگوهای بیشتر</Button>}
        {notice&&<p role="status">{notice}</p>}
        {!session&&<Button onClick={()=>setReload(n=>n+1)}>بارگیری دوباره</Button>}
      </div>
      <div className="didrah-assistant-composer">
        {contextMismatch&&<p role="alert">نسخهٔ تاریخی شاخص با نسخهٔ جاری یکسان نیست؛ برای پرسش دربارهٔ دادهٔ جاری، گفت‌وگوی جدید ایجاد کنید.</p>}
        <DecisionComposer composer={{value:draft,attachments,onChange:setDraft,processing,
          submissionDisabled:!session||contextMismatch||!draft.trim()||draft.length>4000,
          onSubmit:(text,files)=>void send(text,files),
          accept:'.pdf,.docx,.txt,.csv',
          onFilesSelected:report&&session&&report.version.snapshotId===session.dashboard.snapshotId?
            files=>setAttachments(files.slice(0,1).map(file=>({id:crypto.randomUUID(),name:file.name,file}))):undefined,
          onRemoveAttachment:id=>setAttachments(current=>current.filter(file=>file.id!==id))}}/>
        <p>برای تحلیل سند، ابتدا گزارش نسخهٔ جاری را انتخاب کنید. پاسخ‌های پردازش‌نشده به‌صورت نتیجهٔ نهایی نمایش داده نمی‌شوند.</p>
      </div>
    </div>
    <NavigationHistorySidebar groups={[{id:'history',label:'گفت‌وگوها',items:[...conversations].map(([id,title])=>({id,title}))}]}
      activeItemId={conversation} onNewChat={newChat} onSelect={id=>updateParams(next=>{next.set('conversation',id);next.delete('measure');next.delete('snapshot');next.delete('document')})}/>
  </div>
}
