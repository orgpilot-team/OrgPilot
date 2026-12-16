import './review.css'
import { suggestStage } from './progress-stage'
import { Button, Card, Tag, Select } from 'antd'
import { useEffect, useState } from 'react'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { fetchAccountSession } from '../../shared/session/account-session'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { useAssistantPanel } from '../../app/shell/assistant-panel-context'

import { stages } from './weekly'
import type { Stage, Progress } from './weekly'

type Props = { selected?: string; message?: string; clear?: () => void }
type Review = {
  action: string; criterion: string; decisionDay: string; progress: Progress[]
  evidence?: { period: string; value: string; unit: string }[]
   assignmentId: string; startedAt: string | null; due: string }
const url = '/api/account/questions/weekly-decisions/assigned'
const changed = 'didrah-support-review'

export function SupportReviews(props: Props) {
  const { accountSession, dashboardAccessKey, readSuspended } = usePresentationContext()
  if (readSuspended || !dashboardAccessKey || !accountSession?.managerId || accountSession.dashboard?.scopeId !== 'U_SUP') return null
  return <Reviews key={dashboardAccessKey} manager={accountSession.managerId}
    snapshot={accountSession.dashboard.snapshotId} {...props} />
}

function Reviews({ manager, snapshot, selected, message, clear }: Props & { manager: string; snapshot: string }) {
  const { openAssistant } = useAssistantPanel()
  const [today, setToday] = useState('')
  const [stage, setStage] = useState<Stage>()
  const [saved, setSaved] = useState(false)
  useEffect(() => {
    if (message) setSaved(false)
    setStage(suggestStage(message))
  }, [message])
  const [loaded, setLoaded] = useState(false)
  const [tasks, setTasks] = useState<Review[]>([])
  const [revision, setRevision] = useState(0)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState(false)
  useEffect(() => {
    const controller = new AbortController()
    const refresh = () => setRevision(n => n + 1)
    window.addEventListener(changed, refresh)
    window.addEventListener('focus', refresh)
    void (async () => {
      const response = await fetch(url, { signal: controller.signal, cache: 'no-store', redirect: 'error' })
      if (response.status === 404) { setTasks([]); setLoaded(true); return }
      if (!response.ok) throw Error()
      const data = await response.json()
      controller.signal.throwIfAborted()
      if (data.managerId !== manager || data.snapshotId !== snapshot || !Array.isArray(data.tasks)) throw Error()
      setLoaded(true)
      setToday(data.today)
      setTasks(data.tasks)
      setError(false)
    })().catch(() => { if (!controller.signal.aborted) { setError(true); setTasks([]) } })
    return () => {
      controller.abort()
      window.removeEventListener(changed, refresh)
      window.removeEventListener('focus', refresh)
    }
  }, [manager, snapshot, revision])

  async function start() {
    if (!stage || !message) return
    setBusy(true)
    try {
      const signal = AbortSignal.timeout(15000)
      const session = await fetchAccountSession(signal)
      if (session.kind !== 'authenticated' || session.session.managerId !== manager ||
          session.session.dashboard?.snapshotId !== snapshot) throw Error()
      const response = await fetch(url + '/progress', {
        method: 'POST', signal, redirect: 'error', headers: { 'Content-Type': 'application/json',
          'X-OrgPilot-Antiforgery': session.session.antiforgeryToken },
        body: JSON.stringify({ assignmentId: selected, snapshotId: snapshot, report: message, stage, confirmed: true }),
      })
      if (!response.ok) throw Error()
      clear?.()
      setSaved(true)
      window.dispatchEvent(new Event(changed))
    } catch { setError(true) } finally { setBusy(false) }
  }

  if (error) return <p role="alert">وضعیت پیگیری در دسترس نیست. <Button onClick={() => setRevision(n => n + 1)}>بازخوانی</Button></p>
  if (selected && !loaded) return <p role="status">در حال دریافت پیگیری…</p>
  if (selected && !tasks.some(task => task.assignmentId === selected))
    return <p role="status">این پیگیری در دسترس نیست.</p>
  return <>{tasks.filter(t => !selected || t.assignmentId === selected).map(task => {
    const last = task.progress.at(-1)?.stage
    const options = (Object.keys(stages) as Stage[]).filter(s =>
      s === 'executed' || s === 'reviewed' && last !== 'reviewed' || s === 'reviewing' && !last && !task.startedAt)
    const chosen = stage && options.includes(stage) ? stage : undefined
    return <Card className={selected ? "support-review in-chat" : "support-review"} key={task.assignmentId} size="small" title="پیگیری پاسخ اول · پشتیبانی">
      <div><Tag color="processing">{last ? stages[last] : task.startedAt ? stages.reviewing : 'واگذارشده'}</Tag>
      <span> · مهلت {fullDate(task.due)}</span></div>
      <details open={!selected || undefined}>
        <summary>جزئیات تصمیم مدیر ارشد · {fullDate(task.decisionDay)}</summary>
        <p><strong>مسئله</strong> · زمان پاسخ اول در چند روز از هدف فراتر رفت.</p>
        <p><strong>تصمیم تأییدشده</strong> · {task.action}</p>
        <p><strong>مسئولیت شما</strong> · زمان تشکیل صف را با ظرفیت شیفت‌ها مقایسه کنید. جابه‌جایی نیرو به تأیید جداگانه نیاز دارد.</p>
        <p>{task.criterion}</p>
        <details><summary>شواهد واحد پشتیبانی · میانهٔ پاسخ اول</summary>
          {task.evidence?.length ? task.evidence.map(day => <div key={day.period}>{fullDate(day.period)} · {Number(day.value).toLocaleString('fa-IR')} ساعت</div>) : 'شواهد در دسترس نیست.'}
        </details>
      </details>
      {task.progress.map(item => <article className="support-report" key={item.stage}><strong>{fullDate(item.day)} · {stages[item.stage]}</strong>
        <p style={{overflowWrap:'anywhere'}}>{item.report}</p></article>)}
      {!selected ? <Button type="primary" onClick={() => openAssistant(new URLSearchParams({review: task.assignmentId}))}>
        {last === 'executed' ? 'مشاهدهٔ گزارش در دستیار' : 'ثبت وضعیت با دستیار'}</Button> :
        last === 'executed' ? <p role="status">گزارش اجرا ثبت شده است. پیام جدید برای این تصمیم ثبت نمی‌شود. نتیجهٔ شاخص را مدیر ارشد در خانه می‌بیند.</p> :
        message ? <>
          <p className="support-draft">{message}</p>
          <p>{chosen ? 'این وضعیت را برای ' + fullDate(today) + ' ثبت کنم؟' : 'وضعیت را مشخص کنید یا گزارش را دوباره بنویسید.'}</p>
          <strong>وضعیت پیشنهادی</strong>
          <Select aria-label="وضعیت گزارش" style={{width:'100%'}} value={chosen} placeholder="انتخاب وضعیت"
            options={options.map(value => ({value, label: stages[value]}))} onChange={setStage} />
          {chosen === 'executed' && <p>فقط در صورت اجرای واقعی اقدام با مجوز لازم تأیید کنید. این گزارش باعث تغییر شیفت نمی‌شود.</p>}
          <div className="report-actions"><Button type="primary" disabled={!chosen} loading={busy} onClick={start}>تأیید و ثبت گزارش</Button>
          <Button type="text" disabled={busy} onClick={clear}>انصراف</Button></div>
        </> : <p role="status">{saved ? 'گزارش شما ثبت شد.' : 'بررسی یا اجرای این تصمیم تا کجا پیش رفته است؟'}</p>}
    </Card>
  })}</>
}
