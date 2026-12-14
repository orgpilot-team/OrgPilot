import { ReloadOutlined } from '@ant-design/icons'
import { Button, Input, Select, Space, Tag } from 'antd'
import { useEffect, useRef, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import { Panel, SectionHeader } from '../../shared/design-system/patterns/Panel'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { fetchAccountSession } from '../../shared/session/account-session'
import type { AccountSession } from '../../shared/session/account-session'
import { productRequest, productUrl, ProductHttpError } from '../../shared/api/product-http'
import type { ManagementOrganizationView, ManagementKpiPage, ManagementKpiItem, DashboardCatalogResponse,
  DashboardCatalogEntry, OrganizationUnit, OrganizationTeam, OrganizationManager, OrganizationStaff,
  SharedVisualizationSetting, NativeSqlPreviewView } from '../../shared/api/account-contract'
import './management.css'

type OrgDraft = Pick<ManagementOrganizationView,'units'|'teams'|'managers'|'staff'>
type Metric = {scopeId:string;definition:DashboardCatalogEntry}
type Candidate = {value:Record<string,unknown>;operation:string;route:string;managerId:string}
type Preview = (operation:string,route:string,body:unknown,confirmOperation:string,confirmRoute:string)=>Promise<void>
const field=(f:FormData,name:string)=>String(f.get(name)??'').trim()
const nullable=(f:FormData,name:string)=>field(f,name)||null
const commandId=()=>crypto.randomUUID()
const root='configuration/management/'
function read<T>(operation:string,path:string,signal:AbortSignal,params:Record<string,string|number|undefined>={}){
  return productRequest<T>(operation,productUrl(path,params),signal)
}
function Form({children,onSubmit,busy,label}:{children:ReactNode;onSubmit:(data:FormData)=>void;busy:boolean;label:string}){
  function submit(e:FormEvent<HTMLFormElement>){e.preventDefault();onSubmit(new FormData(e.currentTarget))}
  return <form className="management-form" onSubmit={submit}><fieldset disabled={busy}>{children}
    <Button htmlType="submit" type="primary" loading={busy}>{label}</Button></fieldset></form>
}
function Rows<T extends {readonly id:string}>({title,rows,fields,newRow,onChange,busy}:{
  title:string;rows:readonly T[];fields:readonly {key:keyof T;label:string;nullable?:boolean}[];
  newRow:()=>T;onChange:(rows:T[])=>void;busy:boolean
}){
  return <section><h3>{title}</h3>
    {rows.map((row,index)=><div className="management-row" key={index}>
      {fields.map(({key,label,nullable})=><label key={String(key)}>{label}
        <Input disabled={busy} value={String(row[key]??'')} onChange={event=>{
          const value=event.target.value
          onChange(rows.map((item,i)=>i===index?{...item,[key]:nullable&&!value?null:value}:item))
        }}/></label>)}
      <Button disabled={busy} onClick={()=>onChange(rows.filter((_,i)=>i!==index))}>حذف از پیش‌نویس</Button>
    </div>)}
    <Button disabled={busy} onClick={()=>onChange([...rows,newRow()])}>افزودن سطر</Button>
  </section>
}
function OrganizationEditor({org,preview,busy}:{org:ManagementOrganizationView;preview:Preview;busy:boolean}){
  const [draft,setDraft]=useState<OrgDraft>({units:org.units,teams:org.teams,managers:org.managers,staff:org.staff})
  return <Panel><SectionHeader level={2} title="ساختار سازمانی" description={'نسخهٔ جاری: '+org.organizationVersion}/>
    <details><summary>سطوح سازمانی تأییدشده</summary>{org.levelDefinitions.map(l=><p key={l.id}>{l.nameFa} · {l.id}</p>)}</details>
    <Rows<OrganizationUnit> title="واحدها" rows={draft.units} busy={busy} fields={[
      {key:'id',label:'شناسه واحد'},{key:'parentId',label:'والد',nullable:true},{key:'managerId',label:'مدیر'},
      {key:'levelId',label:'شناسه سطح موجود',nullable:true}]}
      newRow={()=>({id:'',parentId:null,managerId:''})} onChange={units=>setDraft(current=>({...current,units}))}/>
    <Rows<OrganizationTeam> title="تیم‌ها" rows={draft.teams} busy={busy} fields={[
      {key:'id',label:'شناسه تیم'},{key:'unitId',label:'واحد'},{key:'managerId',label:'مدیر'},
      {key:'levelId',label:'شناسه سطح موجود',nullable:true}]}
      newRow={()=>({id:'',unitId:'',managerId:''})} onChange={teams=>setDraft(current=>({...current,teams}))}/>
    <Rows<OrganizationManager> title="مدیران" rows={draft.managers} busy={busy} fields={[
      {key:'id',label:'شناسه مدیر'},{key:'scopeId',label:'دامنه'}]}
      newRow={()=>({id:'',scopeId:''})} onChange={managers=>setDraft(current=>({...current,managers}))}/>
    <Rows<OrganizationStaff> title="اعضای تیم" rows={draft.staff} busy={busy} fields={[
      {key:'id',label:'شناسه عضو'},{key:'teamId',label:'تیم'}]}
      newRow={()=>({id:'',teamId:''})} onChange={staff=>setDraft(current=>({...current,staff}))}/>
    <Button type="primary" disabled={busy} onClick={()=>void preview('PreviewOrganizationRevision',root+'organization/preview',
      {commandId:commandId(),baseVersion:org.organizationVersion,...draft},'ConfirmOrganizationRevision',root+'organization/confirm')}>
      پیش‌نمایش تغییر ساختار</Button>
  </Panel>
}
function KpiEditor({item,preview,busy}:{item?:ManagementKpiItem;preview:Preview;busy:boolean}){
  const active=item?.status==='registered'
  const certified=item?.status==='certified_option'
  if(item&&item.status==='data_unavailable')return <PanelState kind="warning" title="تعریف معتبر شاخص در دسترس نیست"/>
  return <Form busy={busy} label="پیش‌نمایش تعریف شاخص" onSubmit={f=>void preview('PreviewManagedKpi',root+'kpi/preview',{
    commandId:commandId(),kpiId:field(f,'kpiId'),entityId:field(f,'entityId'),
    currentDefinitionId:active?item!.definitionId:null,certifiedDefinitionId:certified?item!.definitionId:null,
    certifiedReceiptId:certified?item!.certifiedReceiptId:null,name:field(f,'name'),unit:field(f,'unit'),sql:field(f,'sql'),
    direction:Number(field(f,'direction')),target:nullable(f,'target'),warn:nullable(f,'warn'),crit:nullable(f,'crit'),
    escalateAfterDays:Number(field(f,'escalate')),precision:Number(field(f,'precision')),
  },'ConfirmManagedKpi',root+'kpi/confirm')}>
    <label>شناسه KPI<Input name="kpiId" required maxLength={100} readOnly={Boolean(item)} defaultValue={item?.kpiId}/></label>
    <label>دامنه<Input name="entityId" required maxLength={100} defaultValue={item?.entityId??''}/></label>
    <label>نام شاخص<Input name="name" required defaultValue={item?.name??''}/></label>
    <label>واحد اندازه‌گیری<Input name="unit" required defaultValue={item?.unit??''}/></label>
    <label>عبارت SQL<Input.TextArea name="sql" required rows={4} dir="ltr" defaultValue={item?.sql??''}/></label>
    <label>جهت مطلوب<select name="direction" defaultValue={item?.direction??1}><option value={1}>بیشتر بهتر است</option><option value={-1}>کمتر بهتر است</option></select></label>
    <label>هدف<Input name="target" dir="ltr" defaultValue={item?.target??''}/></label>
    <label>آستانه هشدار<Input name="warn" dir="ltr" defaultValue={item?.warn??''}/></label>
    <label>آستانه بحرانی<Input name="crit" dir="ltr" defaultValue={item?.crit??''}/></label>
    <label>روزهای تشدید<input name="escalate" type="number" min={0} required defaultValue={item?.escalateAfterDays??0}/></label>
    <label>دقت اعشاری<input name="precision" type="number" min={0} max={12} required defaultValue={item?.precision??0}/></label>
  </Form>
}

export function ManagementPage(){
  const [session,setSession]=useState<AccountSession>()
  const [loading,setLoading]=useState(true)
  const [analyticsUnavailable,setAnalyticsUnavailable]=useState(false)
  const [advanced,setAdvanced]=useState(false)
  const [org,setOrg]=useState<ManagementOrganizationView>()
  const [catalog,setCatalog]=useState<ManagementKpiPage>()
  const [mode,setMode]=useState<'active'|'certified'>('active')
  const [selected,setSelected]=useState<string>()
  const [metrics,setMetrics]=useState<Metric[]>([])
  const [thresholdKey,setThresholdKey]=useState<string>()
  const [candidate,setCandidate]=useState<Candidate>()
  const [visualization,setVisualization]=useState<SharedVisualizationSetting>()
  const [sqlPreview,setSqlPreview]=useState<NativeSqlPreviewView>()
  const [notice,setNotice]=useState('')
  const [busy,setBusy]=useState(false)
  const [reload,setReload]=useState(0)
  const lifetime=useRef<AbortController|null>(null)
  useEffect(()=>{
    const controller=new AbortController();lifetime.current=controller
    setLoading(true);setSession(undefined);setAdvanced(false);setOrg(undefined);setMetrics([])
    setCandidate(undefined);setSqlPreview(undefined);setThresholdKey(undefined);setAnalyticsUnavailable(false)
    void(async()=>{
      const s=await fetchAccountSession(controller.signal)
      if(s.kind!=='authenticated'||!s.session.managerId)throw new Error('Forbidden')
      let canManage=false
      try{await read<void>('GetConfigurationAccess','configuration-access',controller.signal);canManage=true}
      catch(error){if(!(error instanceof ProductHttpError&&error.status===403))throw error}
      if(!canManage&&!s.session.dashboard)throw new Error('Forbidden')
      controller.signal.throwIfAborted()
      setSession(s.session);setAdvanced(canManage)
      if(canManage){
        const value=await read<ManagementOrganizationView>('GetManagementOrganization',root+'organization',controller.signal)
        controller.signal.throwIfAborted()
        setOrg(value)
      }
      const d=s.session.dashboard,all:Metric[]=[]
      try{if(d)for(const scope of d.visibleScopes){
        const page=await read<DashboardCatalogResponse>('GetDashboardCatalog','dashboard/catalog',controller.signal,
          {scopeId:scope.id,expectedSnapshotId:d.snapshotId})
        if(page.scopeId!==scope.id||page.snapshot.id!==d.snapshotId||page.snapshot.organizationVersion!==d.organizationVersion||
          page.snapshot.policyVersion!==d.policyVersion)throw new Error('Wrong pin')
        all.push(...page.items.map(definition=>({scopeId:scope.id,definition})))
      }
      if(!controller.signal.aborted)setMetrics(all)
      }catch{if(!controller.signal.aborted){setMetrics([]);setAnalyticsUnavailable(true)}}
    })().catch(()=>{if(!controller.signal.aborted){setSession(undefined);setAdvanced(false);setOrg(undefined);setMetrics([]);setNotice('اطلاعات مدیریتی در دسترس نیست.')}})
      .finally(()=>{if(!controller.signal.aborted)setLoading(false)})
    return()=>{controller.abort();lifetime.current=null}
  },[reload])
  useEffect(()=>{
    setCatalog(undefined);setSelected(undefined)
    if(!advanced||!org)return
    const controller=new AbortController()
    void read<ManagementKpiPage>('GetManagementKpis',root+'kpis',controller.signal,{mode}).then(value=>{
      if(!controller.signal.aborted&&value.organizationVersion===org.organizationVersion&&value.mode===mode)setCatalog(value)
    }).catch(()=>{if(!controller.signal.aborted)setNotice('فهرست شاخص‌ها در دسترس نیست.')})
    return()=>controller.abort()
  },[advanced,org,mode])
  const item=catalog?.items.find(i=>i.definitionId===selected)
  useEffect(()=>{
    setVisualization(undefined)
    if(!item||item.status!=='registered'||!item.entityId)return
    const controller=new AbortController()
    void read<SharedVisualizationSetting>('GetSharedKpiVisualization',root+'visualization',controller.signal,
      {kpiId:item.kpiId,entityId:item.entityId}).then(value=>{
      if(!controller.signal.aborted&&value.definitionId===item.definitionId&&value.kpiId===item.kpiId)setVisualization(value)
    }).catch(()=>{if(!controller.signal.aborted)setNotice('تنظیم نمودار این شاخص در دسترس نیست.')})
    return()=>controller.abort()
  },[item])
  async function current(signal:AbortSignal){
    const value=await fetchAccountSession(signal)
    if(value.kind!=='authenticated'||!value.session.managerId||value.session.managerId!==session?.managerId)
      throw new Error('Session changed')
    return value.session
  }
  async function preview(operation:string,route:string,body:unknown,confirmOperation:string,confirmRoute:string){
    if(busy||!lifetime.current)return
    const signal=lifetime.current.signal
    setBusy(true);setCandidate(undefined);setNotice('')
    try{
      const s=await current(signal)
      const result=await productRequest<Record<string,unknown>>(operation,productUrl(route),signal,{body,token:s.antiforgeryToken})
      if(typeof result.candidateId!=='string'||!result.candidateId)throw new Error('Missing candidate')
      setCandidate({value:result,operation:confirmOperation,route:confirmRoute,managerId:s.managerId!})
    }catch{if(!signal.aborted)setNotice('پیش‌نمایش معتبر ایجاد نشد. مجوز و نسخهٔ جاری را بررسی کنید.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  async function confirm(){
    if(!candidate||busy||!lifetime.current)return
    const signal=lifetime.current.signal
    setBusy(true)
    try{
      const s=await current(signal)
      if(s.managerId!==candidate.managerId)throw new Error('Wrong manager')
      await productRequest<void>(candidate.operation,productUrl(candidate.route),signal,
        {body:{candidateId:candidate.value.candidateId,confirmed:true},token:s.antiforgeryToken})
      setNotice('تأیید ثبت شد. روز مؤثر مطابق پیش‌نمایش سرور است: '+String(candidate.value.effectiveDay??''))
      setCandidate(undefined);setReload(n=>n+1)
    }catch{if(!signal.aborted)setNotice('تأیید انجام نشد. پیش‌نمایش ممکن است منقضی یا متعارض شده باشد.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  async function more(){
    if(!catalog?.nextCursor||!lifetime.current||busy)return
    const signal=lifetime.current.signal
    setBusy(true)
    try{
      const next=await read<ManagementKpiPage>('GetManagementKpis',root+'kpis',lifetime.current.signal,
        {mode,after:catalog.nextCursor,expectedVersion:catalog.configurationVersion})
      if(next.configurationVersion!==catalog.configurationVersion||next.organizationVersion!==catalog.organizationVersion||next.mode!==mode)
        throw new Error('Version changed')
      signal.throwIfAborted()
      setCatalog(current=>current===catalog?{...next,items:[...catalog.items,...next.items.filter(i=>!catalog.items.some(old=>old.definitionId===i.definitionId))]}:current)
    }catch{if(!signal.aborted)setNotice('نسخهٔ فهرست تغییر کرده یا ادامهٔ آن در دسترس نیست.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  async function previewSql(f:FormData){
    if(!lifetime.current||busy||!session?.dashboard)return
    const signal=lifetime.current.signal
    setBusy(true);setSqlPreview(undefined)
    try{
      const s=await current(signal)
      if(!s.dashboard||s.dashboard.snapshotId!==session.dashboard.snapshotId)throw new Error('Projection changed')
      const body={scopeId:field(f,'scope'),sql:field(f,'sql'),expectedSnapshotId:s.dashboard.snapshotId,from:field(f,'from'),through:field(f,'through')}
      const value=await productRequest<NativeSqlPreviewView>('PreviewNativeKpiSql',productUrl(root+'kpi/sql-preview'),signal,
        {body,token:s.antiforgeryToken})
      if(value.scopeId!==body.scopeId||value.snapshotId!==body.expectedSnapshotId||value.from!==body.from||value.through!==body.through)
        throw new Error('Wrong preview')
      setSqlPreview(value)
    }catch{if(!signal.aborted)setNotice('پیش‌نمایش SQL معتبر در دسترس نیست.')}
    finally{if(!signal.aborted)setBusy(false)}
  }
  const metricKey=(m:Metric)=>m.scopeId+'|'+m.definition.kpiId
  const threshold=metrics.find(m=>metricKey(m)===thresholdKey)
  return <section className="management-page">
    <header className="management-page__header">
      <h1>مرکز مدیریت</h1>
      <Button size="small" icon={<ReloadOutlined aria-hidden />} aria-label="بارگیری دوباره" title="بارگیری دوباره"
        onClick={()=>{setCandidate(undefined);setReload(n=>n+1)}} disabled={busy||loading}/>
    </header>
    {loading&&<PanelState kind="loading" title="در حال بررسی مجوز تنظیمات"/>}
    {!loading&&!session&&<PanelState kind="warning" title="اطلاعات مدیریتی در دسترس نیست"/>}
    {analyticsUnavailable&&<PanelState kind="warning" title="فهرست تحلیلی در دسترس نیست" description="تنظیمات مستقل سازمان همچنان قابل استفاده است."/>}
    {notice&&<p role="status">{notice}</p>}
    {candidate&&<Panel surface="raised"><SectionHeader level={2} title="پیش‌نمایش معتبر برای تأیید"/>
      <p>تغییر فقط با تأیید همین شناسه ثبت می‌شود. هیچ داده‌ای در این مرحله فعال نشده است.</p>
      <pre>{JSON.stringify(candidate.value,null,2)}</pre>
      <Space><Button type="primary" disabled={busy} onClick={()=>void confirm()}>تأیید همین پیش‌نمایش</Button>
        <Button disabled={busy} onClick={()=>setCandidate(undefined)}>انصراف</Button></Space>
    </Panel>}
    {advanced&&org&&<OrganizationEditor key={org.organizationVersion} org={org} preview={preview} busy={busy}/>}
    {advanced&&org&&<Panel><SectionHeader level={2} title="مدیریت شاخص‌ها"/>
      <Space wrap><Select aria-label="نوع فهرست شاخص" value={mode} disabled={busy} onChange={setMode} options={[
        {value:'active',label:'ثبت‌شده'},{value:'certified',label:'قابل ثبت با گواهی'}]}/>
        <Select aria-label="انتخاب شاخص" value={selected} disabled={busy} allowClear onChange={setSelected} placeholder="تعریف شاخص جدید"
          options={(catalog?.items??[]).map(i=>({value:i.definitionId,label:i.kpiId+' · '+(i.name??i.status)+(i.disabled?' · غیرفعال':'')}))}/>
        {catalog?.nextCursor&&<Button disabled={busy} onClick={()=>void more()}>شاخص‌های بیشتر</Button>}</Space>
      {item&&<Tag>{item.status}{item.disabled?' · غیرفعال':''}</Tag>}
      <KpiEditor key={item?.definitionId??mode} item={item} preview={preview} busy={busy}/>
      {item?.status==='registered'&&item.entityId&&<>
        <Button disabled={busy} onClick={()=>void preview('PreviewKpiAvailability',root+'availability/preview',
          {commandId:commandId(),kpiId:item.kpiId,entityId:item.entityId,currentDefinitionId:item.definitionId,disabled:!item.disabled},
          'ConfirmKpiAvailability',root+'availability/confirm')}>{item.disabled?'پیش‌نمایش فعال‌سازی':'پیش‌نمایش غیرفعال‌سازی'}</Button>
        {visualization&&<Form busy={busy} label="پیش‌نمایش نوع نمودار" onSubmit={f=>void preview('PreviewSharedKpiVisualization',root+'visualization/preview',
          {commandId:commandId(),kpiId:item.kpiId,entityId:item.entityId,definitionId:visualization.definitionId,
            baseVersion:visualization.baseVersion,chartType:field(f,'chartType')},'ConfirmSharedKpiVisualization',root+'visualization/confirm')}>
          <label>نوع نمودار<select name="chartType" defaultValue={visualization.chartType}><option value="line">خطی</option><option value="bar">میله‌ای</option></select></label>
        </Form>}
      </>}
      {session?.dashboard&&<><SectionHeader level={3} title="پیش‌نمایش زندهٔ SQL"/>
        <Form busy={busy} label="اجرای پیش‌نمایش محدود" onSubmit={f=>void previewSql(f)}>
          <label>دامنه<Input name="scope" required defaultValue={item?.entityId??session.dashboard.scopeId}/></label>
          <label>SQL<Input.TextArea name="sql" rows={3} dir="ltr" required defaultValue={item?.sql??''}/></label>
          <label>از تاریخ<input name="from" type="date" required/></label><label>تا تاریخ<input name="through" type="date" required/></label>
        </Form>
        {sqlPreview&&<><p>نتیجهٔ تشخیصی؛ جایگزین ثبت یا گواهی شاخص نیست.</p><pre>{JSON.stringify(sqlPreview,null,2)}</pre></>}
      </>}
    </Panel>}
    {session?.dashboard&&!analyticsUnavailable&&!loading&&<Panel><SectionHeader level={2} title="اولویت‌های شخصی و آستانه‌های مجاز"/>
      <details><summary>شناسه‌های شاخص قابل مشاهده در نسخهٔ جاری</summary>{metrics.map(m=><p key={metricKey(m)}>{m.scopeId} · {m.definition.kpiId} · {m.definition.label}</p>)}</details>
      <Form busy={busy} label="پیش‌نمایش اولویت" onSubmit={f=>void preview('PreviewManagerPriority','configuration/priority/preview',
        {commandId:commandId(),orderedKpiIds:field(f,'ids').split(/[,،\s]+/u).filter(Boolean)},'ConfirmManagerPriority','configuration/priority/confirm')}>
        <label>شناسه شاخص‌ها به ترتیب اولویت<Input.TextArea name="ids" required rows={3} placeholder="شناسه‌ها را به ترتیب وارد کنید"/></label>
      </Form>
      <Select aria-label="شاخص برای تنظیم آستانه" value={thresholdKey} onChange={setThresholdKey}
        options={metrics.map(m=>({value:metricKey(m),label:m.scopeId+' · '+m.definition.label}))}/>
      {threshold&&<Form key={thresholdKey} busy={busy} label="پیش‌نمایش آستانه" onSubmit={f=>void preview('PreviewKpiThreshold','configuration/threshold/preview',
        {commandId:commandId(),kpiId:threshold.definition.kpiId,entityId:threshold.scopeId,currentDefinitionId:threshold.definition.definitionId,
          target:nullable(f,'target'),warn:nullable(f,'warn')},'ConfirmKpiThreshold','configuration/threshold/confirm')}>
        <label>هدف<Input name="target" dir="ltr" defaultValue={threshold.definition.target??''}/></label>
        <label>هشدار<Input name="warn" dir="ltr" defaultValue={threshold.definition.warn??''}/></label>
      </Form>}
    </Panel>}
  </section>
}
