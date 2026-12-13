import { CalendarOutlined, CheckCircleOutlined, ClockCircleOutlined, LinkOutlined, WarningOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useId } from 'react'

export const actionStatuses = {
  Scheduled: { label: 'برنامه‌ریزی‌شده', icon: CalendarOutlined },
  InProgress: { label: 'در حال انجام', icon: ClockCircleOutlined },
  Executed: { label: 'انجام‌شده', icon: CheckCircleOutlined },
}

export const overdueStatus = { label: 'معوق', icon: WarningOutlined }
export type ActionStatus = keyof typeof actionStatuses
export const actionUnavailable = 'در دسترس نیست'
export const actionWithheld = 'دسترسی محدود است'

export type ActionTrackingEntry = {
  id: string
  title: string
  description: string | null
  scope: string
  assignee: string
  status: ActionStatus
  deadline: string
  overdue: boolean
  waitingForPrerequisite: boolean
  decision: { id: string; title: string | null; proposer: string | null; approver: string | null; withheld?: boolean }
  prerequisiteVisibility?: string
  prerequisite?: { id: string; title: string; status: ActionStatus; scope?: string; assignee?: string; deadline?: string }
  history: readonly {
    id?: string; status: ActionStatus; actor: string; timestamp: string; executedAt?: string | null; evidenceRef?: string | null
  }[]
  executedAt?: string
  evidenceRef?: string
}

const dateTimeFormat = new Intl.DateTimeFormat('fa-IR', {
  dateStyle: 'medium',
  timeStyle: 'short',
  timeZone: 'Asia/Tehran',
})

export function ActionDateTime({ value }: { value: string }) {
  return <time dateTime={value}>{dateTimeFormat.format(new Date(value))}</time>
}

export function ActionStatusLabel({ status }: { status: ActionStatus | 'Overdue' }) {
  const { label, icon: Icon } = status === 'Overdue' ? overdueStatus : actionStatuses[status]
  return <span className="hm-actions__status" data-status={status}><Icon aria-hidden="true" />{label}</span>
}

export function ActionItem({ action, onDetails }: {
  action: ActionTrackingEntry
  onDetails: (trigger: HTMLElement) => void
}) {
  const titleId = useId()

  return (
    <li className="hm-actions__item">
      <div className="hm-actions__item-copy">
        <div className="hm-actions__item-heading">
          <h3 id={titleId}>{action.title}</h3>
          <ActionStatusLabel status={action.status} />
          {action.overdue && <ActionStatusLabel status="Overdue" />}
          {(action.prerequisite || action.prerequisiteVisibility === 'withheld') && (
            <span className="hm-actions__status">
              <LinkOutlined aria-hidden="true" />
              {action.waitingForPrerequisite ? 'در انتظار پیش‌نیاز' : 'دارای پیش‌نیاز'}
            </span>
          )}
        </div>
        <dl className="hm-actions__item-meta">
          <div><dt>دامنه</dt><dd>{action.scope}</dd></div>
          <div><dt>مسئول اجرا</dt><dd>{action.assignee}</dd></div>
          <div><dt>مهلت</dt><dd><ActionDateTime value={action.deadline} /></dd></div>
          <div>
            <dt>تصمیم مرتبط</dt>
            <dd>
              <span className="hm-actions__decision-reference">
                <bdi dir="ltr">{action.decision.id}</bdi> · {action.decision.title ??
                  (action.decision.withheld ? actionWithheld : actionUnavailable)}
              </span>
            </dd>
          </div>
        </dl>
      </div>
      <Button size="small" aria-haspopup="dialog" aria-describedby={titleId}
        onClick={event => onDetails(event.currentTarget)}>مشاهده جزئیات</Button>
    </li>
  )
}
