import { Button, Card, Space, Tag } from 'antd'
import { useEffect, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { usePresentationContext } from '../../../../shared/session/PresentationContext'
import { useAssistantPanel } from '../../../../app/shell/assistant-panel-context'
import { DecisionDraftForm, DecisionReviewForm, ReportProposalForm } from './DecisionForms'
import type { SubmitDecision } from './DecisionForms'
import { readWorklist, writeDecision } from './decision-worklist'
import type { Decision, Task, Worklist } from './decision-worklist'

const states: Record<string, string> = {
  Pending: 'در انتظار بررسی', Confirmed: 'تأییدشده', RevisionRequested: 'نیازمند اصلاح',
  Rejected: 'ردشده', Scheduled: 'زمان‌بندی‌شده', InProgress: 'در حال انجام', Executed: 'اجراشده',
}

const dates = new Intl.DateTimeFormat('fa-IR', { dateStyle: 'medium', timeStyle: 'short' })
const dateTime = (date: string) => dates.format(new Date(date))
const comparisons = ['بیشتر از', 'حداقل', 'کمتر از', 'حداکثر']
const effects: Record<string, string> = {
  improved: 'بهبود شاخص', worsened: 'افت شاخص', no_change: 'بدون تغییر مشاهده‌شده',
  too_early: 'پنجرهٔ سنجش کامل نشده', not_isolatable: 'اثر قابل جدا کردن نیست',
  insufficient_data: 'دادهٔ کافی برای ارزیابی موجود نیست',
}

function TaskRow({ decision, task, submit, busy }: {
  decision: Decision; task: Task; submit: SubmitDecision; busy: boolean
}) {
  const path = '/' + decision.id + '/tasks/' + task.id
  function record(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const data = new FormData(event.currentTarget)
    submit(path, {
      commandId: crypto.randomUUID(), status: 2,
      executedAt: new Date(String(data.get('executedAt'))).toISOString(),
      evidenceReference: String(data.get('evidenceReference') ?? '').trim() || null,
    })
  }

  const prerequisite = decision.tasks.find(item => item.id === task.prerequisiteId)
  return (
    <li>
      <Space wrap>
        <strong>{task.action}</strong>
        <Tag>{states[task.status]}</Tag>
        {task.overdue && <Tag color="warning">از سررسید گذشته</Tag>}
        {task.waitingForPrerequisite && <Tag>در انتظار پیش‌نیاز</Tag>}
      </Space>
      <p>مسئول {task.assigneeId} · دامنه {task.scopeId} · سررسید {dateTime(task.dueAt)}</p>
      {prerequisite && <p>پیش‌نیاز {prerequisite.action}</p>}
      {task.history.length > 0 && <ul aria-label="سابقهٔ وظیفه">
        {task.history.map(item => (
          <li key={item.update.status}>
            {item.actorId} · ثبت در {dateTime(item.recordedAt)}
            {item.update.executedAt && <> · اجرا در {dateTime(item.update.executedAt)}</>}
            {item.update.evidenceReference && <> · مرجع {item.update.evidenceReference}</>}
          </li>
        ))}
      </ul>}
      {task.canUpdate && task.status !== 'Executed' && !task.waitingForPrerequisite && (
        <>
          {task.status === 'Scheduled' && <Button disabled={busy} onClick={() =>
            submit(path, { commandId: crypto.randomUUID(), status: 1, executedAt: null, evidenceReference: null })}>
            ثبت شروع کار
          </Button>}
          <form onSubmit={record}>
            <fieldset disabled={busy}>
              <legend>ثبت اجرا</legend>
              <label>زمان اجرای واقعی <input name="executedAt" type="datetime-local" step={1} required /></label>
              <label>مرجع مدرک <input name="evidenceReference" maxLength={500} /></label>
              <Button htmlType="submit" type="primary">ثبت اجرا</Button>
            </fieldset>
          </form>
        </>
      )}
    </li>
  )
}

export function OperationalDecisionWorklist() {
  const { dashboardAccessKey, capabilities } = usePresentationContext()
  const { openAssistant } = useAssistantPanel()
  const [result, setResult] = useState<{ key: string | null; value: Worklist }>()
  const [loadError, setLoadError] = useState<string | null>()
  const [writeError, setWriteError] = useState(false)
  const [busy, setBusy] = useState(false)
  const [refresh, setRefresh] = useState(0)
  const [draft, setDraft] = useState(false)
  const commandLifetime = useRef<AbortController | null>(null)
  useEffect(() => {
    const controller = new AbortController()
    commandLifetime.current = controller
    return () => { controller.abort(); commandLifetime.current = null }
  }, [dashboardAccessKey])
  useEffect(() => {
    const controller = new AbortController()
    readWorklist(controller.signal)
      .then(value => { if (!controller.signal.aborted) { setResult({ key: dashboardAccessKey, value }); setLoadError(undefined) } })
      .catch(() => { if (!controller.signal.aborted) setLoadError(dashboardAccessKey) })
    return () => controller.abort()
  }, [dashboardAccessKey, refresh])

  const payload = result?.key === dashboardAccessKey ? result.value : undefined

  async function submit(path: string, data: unknown) {
    if (!payload || busy || !commandLifetime.current) return
    const signal = commandLifetime.current.signal
    setBusy(true)
    setWriteError(false)
    try {
      await writeDecision(payload.antiforgeryToken, path, data, signal)
      signal.throwIfAborted()
      setDraft(false)
      setRefresh(count => count + 1)
    } catch {
      if (!signal.aborted) setWriteError(true)
    } finally {
      if (!signal.aborted) setBusy(false)
    }
  }

  return (
    <section className="decision-worklist" aria-label="کارتابل پیگیری">
      <h1>کارتابل پیگیری</h1>
      {capabilities.includes('assistant') && <Button onClick={() => openAssistant()}>پرسش از دستیار</Button>}
      {loadError === dashboardAccessKey && (
        <>
          <PanelState kind="error" title="کارتابل در دسترس نیست" />
          <Button onClick={() => setRefresh(count => count + 1)}>تلاش دوباره</Button>
        </>
      )}
      {!payload && loadError !== dashboardAccessKey && <PanelState kind="loading" title="در حال دریافت کارتابل" />}
      {payload && loadError !== dashboardAccessKey && (
        <>
          {writeError && <p role="alert">تغییر ذخیره نشد. مجوز، اطلاعات و وضعیت فعلی تصمیم را بررسی کنید.</p>}
          {payload.worklist.canPropose && (
            <Button onClick={() => setDraft(open => !open)}>{draft ? 'بستن فرم' : 'پیشنهاد تصمیم'}</Button>
          )}
          {draft && payload.worklist.canPropose &&
            <DecisionDraftForm scopes={payload.worklist.visibleScopes} submit={submit} busy={busy} />}
          {payload.worklist.proposals.map(proposal => (
            <ReportProposalForm key={proposal.sourceRef} proposal={proposal} submit={submit} busy={busy} />
          ))}
          {!payload.worklist.decisions.length && !payload.worklist.proposals.length &&
            <PanelState kind="empty" title="تصمیم یا وظیفه‌ای برای پیگیری وجود ندارد" />}
          {payload.worklist.decisions.map(decision => (
            <Card key={decision.id} title={decision.action ?? 'وظیفه‌های واگذارشده'}>
              <Tag>{states[decision.status]}</Tag>
              {decision.affectedScopes && <p>دامنه‌ها {decision.affectedScopes.join('، ')}</p>}
              {decision.deadline && <p>مهلت تصمیم <time dateTime={decision.deadline}>{decision.deadline}</time></p>}
              {decision.criterion && <ul>
                <li>شاخص هدف {decision.criterion.target.kpiId} · دامنه {decision.criterion.target.entityId}
                  {' · '}{comparisons[decision.criterion.target.comparison]} {decision.criterion.target.value}</li>
                <li>حد محافظ {decision.criterion.guardrail.kpiId} · دامنه {decision.criterion.guardrail.entityId}
                  {' · '}{comparisons[decision.criterion.guardrail.comparison]} {decision.criterion.guardrail.value}</li>
                <li>دورهٔ سنجش {decision.criterion.measurementDays} روز</li>
              </ul>}
              {decision.approverId && <p>تأییدکننده {decision.approverId}</p>}
              {decision.feedback && <p>درخواست اصلاح {decision.feedback}</p>}
              {decision.measurementStartsAt && <p>شروع پنجرهٔ سنجش اثر {dateTime(decision.measurementStartsAt)}</p>}
              {decision.effect && <p>نتیجهٔ سنجش {effects[decision.effect.status] ?? 'نامشخص'}
                {' · '}داده‌ها تا <time dateTime={decision.effect.evaluatedThrough}>{decision.effect.evaluatedThrough}</time>
              </p>}
              {decision.tasks.length > 0 && <ol>
                {decision.tasks.map(task => <TaskRow key={task.id} decision={decision} task={task} submit={submit} busy={busy} />)}
              </ol>}
              {decision.canReview &&
                <DecisionReviewForm decision={decision} context={payload.worklist} submit={submit} busy={busy} />}
              {decision.canRevise &&
                <DecisionDraftForm scopes={payload.worklist.visibleScopes} decision={decision} submit={submit} busy={busy} />}
            </Card>
          ))}
        </>
      )}
    </section>
  )
}
