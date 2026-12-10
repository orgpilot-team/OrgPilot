import { Button, Input, Checkbox } from 'antd'
import { useEffect,useRef,useState } from 'react'
import { Panel } from '../../shared/design-system/patterns/Panel'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { fetchAccountSession } from '../../shared/session/account-session'
import { confirmFirstInstall,readFirstInstallAccess } from './first-install-api'
import type { FirstInstallAccess } from './first-install-api'

export function SetupPage(){
  const [access,setAccess]=useState<FirstInstallAccess>()
  const [loading,setLoading]=useState(true)
  const [reload,setReload]=useState(0)
  const [operationId,setOperationId]=useState<string>(()=>crypto.randomUUID())
  const [organizationName,setOrganization]=useState('')
  const [managerName,setManager]=useState('')
  const [username,setUsername]=useState('')
  const [temporaryPassword,setPassword]=useState('')
  const [confirmed,setConfirmed]=useState(false)
  const [busy,setBusy]=useState(false)
  const [notice,setNotice]=useState('')
  const [done,setDone]=useState(false)
  const lifetime=useRef<AbortController|null>(null)
  useEffect(()=>{
    const controller=new AbortController();lifetime.current=controller
    setLoading(true);setAccess(undefined);setNotice('')
    void readFirstInstallAccess(controller.signal).then(value=>{
      if(controller.signal.aborted)return
      if(!value){setNotice('راه‌اندازی اولیه در این نشست مجاز یا در دسترس نیست.');return}
      setAccess(value)
      if(value.state==='resume'){
        setOperationId(value.operationId!);setOrganization(value.organizationName!);setManager(value.managerName!);setUsername(value.username!)
      }
    }).catch(()=>{if(!controller.signal.aborted)setNotice('راه‌اندازی اولیه در دسترس نیست.')})
      .finally(()=>{if(!controller.signal.aborted)setLoading(false)})
    return ()=>{controller.abort();lifetime.current=null}
  },[reload])
  async function submit(){
    if(!access||busy||!confirmed||!lifetime.current)return
    const signal=lifetime.current.signal
    setBusy(true);setNotice('')
    try{
      const s=await fetchAccountSession(signal)
      if(s.kind!=='authenticated'||!s.session.canManageAccounts)throw new Error('Forbidden')
      await confirmFirstInstall(s.session.antiforgeryToken,{operationId,organizationName:organizationName.trim(),
        managerName:managerName.trim(),username:username.trim(),temporaryPassword,confirmed:true},signal)
      signal.throwIfAborted()
      setDone(true);setPassword('');setNotice('راه‌اندازی اولیه تکمیل شد. از حساب مدیر حساب‌ها خارج و با مدیر ارشد جدید وارد شوید.')
    }catch{
      if(!signal.aborted){
        setNotice('تکمیل تأیید نشد. برای بازیابی، همان شناسه و مشخصات تأییدشده را نگه دارید.')
        try{
          const plan=await readFirstInstallAccess(signal)
          if(plan?.state==='resume'){
            setAccess(plan);setOperationId(plan.operationId!);setOrganization(plan.organizationName!);
            setManager(plan.managerName!);setUsername(plan.username!)
          }
        }catch{/* No new reservation is manufactured on recovery failure. */}
      }
    }finally{if(!signal.aborted)setBusy(false)}
  }
  return <Panel><h1>راه‌اندازی اولیهٔ سازمان</h1>
    {loading&&<PanelState kind="loading" title="در حال بررسی وضعیت راه‌اندازی"/>}
    {!loading&&!access&&!done&&<Button onClick={()=>setReload(n=>n+1)}>تلاش دوباره</Button>}
    {access&&!done&&<form onSubmit={event=>{event.preventDefault();void submit()}}>
      <fieldset disabled={busy}>
        <legend>{access.state==='resume'?'ادامهٔ عملیات رزروشده':'تعریف سازمان و مدیر ارشد'}</legend>
        <label>نام سازمان<Input required maxLength={200} value={organizationName} readOnly={access.state==='resume'} onChange={e=>setOrganization(e.target.value)}/></label>
        <label>نام مدیر ارشد<Input required maxLength={200} value={managerName} readOnly={access.state==='resume'} onChange={e=>setManager(e.target.value)}/></label>
        <label>نام کاربری<Input required maxLength={100} pattern="[a-z0-9._-]+" value={username} readOnly={access.state==='resume'} onChange={e=>setUsername(e.target.value)}/></label>
        <label>رمز موقت<Input.Password required minLength={12} maxLength={128} autoComplete="new-password" value={temporaryPassword} onChange={e=>setPassword(e.target.value)}/></label>
        <Checkbox checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}>ایجاد یک‌بارهٔ سازمان و حساب مدیر ارشد را تأیید می‌کنم.</Checkbox>
        <Button htmlType="submit" type="primary" disabled={!confirmed||busy} loading={busy}>تأیید راه‌اندازی</Button>
      </fieldset>
    </form>}
    {notice&&<p role="status">{notice}</p>}
  </Panel>
}
