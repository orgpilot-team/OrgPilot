import { Button, Checkbox, Input } from 'antd'
import { useEffect, useRef, useState } from 'react'
import { Panel } from '../../shared/design-system/patterns/Panel'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { fetchAccountSession } from '../../shared/session/account-session'
import { readFirstInstallAccess } from './first-install-api'

// Account administration is a separate authority; this page never reads KPI,
// organization-management, or individual evidence. Only the server binds IDs.
export function AccountProvisioningPage() {
  const [authorized,setAuthorized]=useState<boolean>()
  const [managerId,setManagerId]=useState('')
  const [username,setUsername]=useState('')
  const [password,setPassword]=useState('')
  const [confirmed,setConfirmed]=useState(false)
  const [busy,setBusy]=useState(false)
  const [notice,setNotice]=useState('')
  const lifetime=useRef<AbortController|null>(null)
  useEffect(()=>{
    const controller=new AbortController();lifetime.current=controller
    void (async()=>{
      const session=await fetchAccountSession(controller.signal)
      if(session.kind!=='authenticated'||!session.session.canManageAccounts) return false
      return await readFirstInstallAccess(controller.signal)===null
    })().then(value=>{if(!controller.signal.aborted)setAuthorized(value)})
      .catch(()=>{if(!controller.signal.aborted)setAuthorized(false)})
    return ()=>{controller.abort();lifetime.current=null}
  },[])
  async function submit(){
    if(!authorized||!confirmed||busy||!lifetime.current)return
    const signal=lifetime.current.signal
    setBusy(true);setNotice('')
    try{
      const session=await fetchAccountSession(signal)
      if(session.kind!=='authenticated'||!session.session.canManageAccounts)throw new Error('Forbidden')
      if(await readFirstInstallAccess(signal)!==null)throw new Error('First install required')
      const response=await fetch('/api/account/managers',{method:'POST',credentials:'same-origin',cache:'no-store',redirect:'manual',
        headers:{'Content-Type':'application/json','X-OrgPilot-Antiforgery':session.session.antiforgeryToken},
        body:JSON.stringify({managerId:managerId.trim(),username:username.trim(),temporaryPassword:password}),
        signal:AbortSignal.any([signal,AbortSignal.timeout(60_000)])})
      signal.throwIfAborted()
      if(response.status!==204)throw new Error('Provisioning not confirmed')
      setManagerId('');setUsername('');setConfirmed(false)
      setNotice('حساب ایجاد و به شناسهٔ مدیر متصل شد. تغییر رمز موقت در نخستین ورود الزامی است.')
    }catch{if(!signal.aborted)setNotice('ایجاد حساب تأیید نشد. شناسهٔ معتبر مدیر و وضعیت حساب را بررسی کنید؛ از ارسال دوبارهٔ کورکورانه خودداری کنید.')}
    finally{if(!signal.aborted){setPassword('');setConfirmed(false);setBusy(false)}}
  }
  return <Panel><h1>ایجاد حساب مدیران</h1>
    {authorized===undefined&&<PanelState kind="loading" title="در حال بررسی مجوز ایجاد حساب"/>}
    {authorized===false&&<PanelState kind="warning" title="دسترسی ایجاد حساب در دسترس نیست"/>}
    {authorized&&<form onSubmit={event=>{event.preventDefault();void submit()}}>
      <fieldset disabled={busy}>
        <legend>اتصال حساب جدید به مدیر موجود در ساختار سازمانی</legend>
        <label>شناسه مدیر<Input required maxLength={100} value={managerId} onChange={e=>{setManagerId(e.target.value);setConfirmed(false)}}/></label>
        <label>نام کاربری<Input required maxLength={100} pattern="[a-z0-9._-]+" value={username} onChange={e=>{setUsername(e.target.value);setConfirmed(false)}}/></label>
        <label>رمز موقت<Input.Password required minLength={12} maxLength={128} autoComplete="new-password" value={password} onChange={e=>{setPassword(e.target.value);setConfirmed(false)}}/></label>
        <Checkbox checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}>ایجاد این حساب و اتصال به شناسهٔ مدیر را تأیید می‌کنم.</Checkbox>
        <Button type="primary" htmlType="submit" disabled={!confirmed||busy} loading={busy}>ایجاد حساب</Button>
      </fieldset>
    </form>}
    {notice&&<p role="status">{notice}</p>}
  </Panel>
}
