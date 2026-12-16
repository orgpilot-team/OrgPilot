import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { SupportReviews } from '../../../decisions/SupportReviews'
import { Button, Card, Space, Tag } from 'antd'
import { useEffect, useState } from 'react'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { usePresentationContext } from '../../../../shared/session/PresentationContext'
import { useAssistantPanel } from '../../../../app/shell/assistant-panel-context'
import { readWorklist } from './decision-worklist'
import type { Task, Worklist } from './decision-worklist'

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

function TaskRow({ task, tasks }: { task: Task; tasks: readonly Task[] }) {
  const prerequisite = tasks.find(item => item.id === task.prerequisiteId)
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
    </li>
  )
}

export function OperationalDecisionWorklist() {
  const { dashboardAccessKey, capabilities } = usePresentationContext()
  const { openAssistant } = useAssistantPanel()
  const [result, setResult] = useState<{ key: string | null; value: Worklist }>()
  const [loadError, setLoadError] = useState<string | null>()
  const [refresh, setRefresh] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    readWorklist(controller.signal)
      .then(value => { if (!controller.signal.aborted) { setResult({ key: dashboardAccessKey, value }); setLoadError(undefined) } })
      .catch(() => { if (!controller.signal.aborted) setLoadError(dashboardAccessKey) })
    return () => controller.abort()
  }, [dashboardAccessKey, refresh])

  const payload = result?.key === dashboardAccessKey ? result.value : undefined

  return (
    <section className="decision-worklist" aria-label="کارتابل پیگیری">
      <Panel density="compact" surface="raised">
      <SectionHeader level={2} title="کارتابل پیگیری" actions={capabilities.includes('assistant') && <Button onClick={() => openAssistant()}>پرسش از دستیار</Button>} />
      <SupportReviews />
      {loadError === dashboardAccessKey && (
        <>
          <PanelState kind="error" title="کارتابل در دسترس نیست" />
          <Button onClick={() => setRefresh(count => count + 1)}>تلاش دوباره</Button>
        </>
      )}
      {!payload && loadError !== dashboardAccessKey && <PanelState kind="loading" title="در حال دریافت کارتابل" />}
      {payload && loadError !== dashboardAccessKey && (
        <>
          {payload.worklist.proposals.map(proposal => <Card key={proposal.sourceRef} title="پیشنهاد در انتظار بررسی">{proposal.action}</Card>)}
          {!payload.worklist.decisions.length && !payload.worklist.proposals.length &&
            <p className="follow-empty">پیگیری فعالی ندارید.</p>}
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
                {decision.tasks.map(task => <TaskRow key={task.id} tasks={decision.tasks} task={task} />)}
              </ol>}
            </Card>
          ))}
        </>
      )}
    </Panel>
    </section>
  )
}
