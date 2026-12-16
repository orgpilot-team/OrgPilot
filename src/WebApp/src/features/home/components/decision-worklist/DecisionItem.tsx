import { CheckCircleOutlined, ClockCircleOutlined, CloseCircleOutlined, EditOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useId } from 'react'

export const decisionStatus = {
  Registered: { label: 'ثبت‌شدهٔ قبلی', icon: ClockCircleOutlined },
  Pending: { label: 'در انتظار بررسی', icon: ClockCircleOutlined },
  RevisionRequested: { label: 'نیازمند اصلاح', icon: EditOutlined },
  Confirmed: { label: 'تأییدشده', icon: CheckCircleOutlined },
  Rejected: { label: 'ردشده', icon: CloseCircleOutlined },
}

export type DecisionStatus = keyof typeof decisionStatus

export const decisionUnavailable = 'در دسترس نیست'
export const decisionWithheld = 'دسترسی محدود است'

export type DecisionListEntry = {
  id: string
  conversationId?: string
  title: string
  status: DecisionStatus
  scope: string | null
  proposer: string | null
  source: string | null
  reviewStatus?: string
  deadline: string | null
  isAuthor?: boolean
  withheld?: boolean
}

export type DecisionWorklistEntry = DecisionListEntry & {
  createdOn?: string
  problem: string | null
  selectedOption: string | null
  rationale: string | null
  impact: { estimate: string | null; cost: string | null; risks: string | null; confidence: string | number | null }
  execution: {
    owner: string | null
    targetKpi: string | null
    targetCondition: string | null
    guardrail: string | null
    measurementPeriod: string | null
    plan: string | null
    planCoverage?: string
    visibleTaskCount?: number | string
    tasks?: readonly { id: string; action: string; scope: string; assignee: string; deadline: string }[]
  }
  evidence: {
    kpis: readonly string[]; signals: readonly string[]; supporting: string | null; reference: string | null
    reportVersionRef?: string | null; reportId?: string | null; documentRef?: string | null
    fragments?: readonly string[]; availability?: string
  }
  historyCoverage?: string
  history: readonly {
    id?: string; date: string; event: string | null; version?: number | string; status?: DecisionStatus
    detail?: string; actor?: string
  }[]
}

const dateFormat = new Intl.DateTimeFormat('fa-IR', { dateStyle: 'medium', timeZone: 'UTC' })

export function DecisionDate({ date }: { date: string | null }) {
  if (!date) return decisionUnavailable
  return <time dateTime={date}>{dateFormat.format(new Date(date))}</time>
}

export function DecisionStatusLabel({ status }: { status: DecisionStatus }) {
  const { icon: Icon, label } = decisionStatus[status]
  return <span className="hm-decisions__status" data-status={status}><Icon aria-hidden="true" />{label}</span>
}

export function DecisionItem({ decision, onDetails }: {
  decision: DecisionListEntry
  onDetails: (trigger: HTMLElement) => void
}) {
  const titleId = useId()
  const missing = decision.withheld ? decisionWithheld : decisionUnavailable

  return (
    <li className="hm-decisions__item" data-status={decision.status}>
      <div className="hm-decisions__item-copy">
        <div className="hm-decisions__item-heading">
          <h3 id={titleId}>{decision.title}</h3>
          <DecisionStatusLabel status={decision.status} />
        </div>
        <dl className="hm-decisions__item-meta">
          <div><dt>دامنه</dt><dd>{decision.scope ?? missing}</dd></div>
          <div><dt>پیشنهاددهنده</dt><dd>{decision.proposer ?? missing}</dd></div>
          <div><dt>منبع</dt><dd>{decision.source ?? missing}</dd></div>
          <div><dt>{decision.conversationId && !decision.reviewStatus ? 'مهلت پیشنهادی' : 'مهلت'}</dt><dd>{decision.deadline ? <DecisionDate date={decision.deadline} /> : missing}</dd></div>
          {decision.conversationId && <div><dt>پیگیری</dt><dd>{decision.reviewStatus ?? (decision.status === 'Pending' ? 'بررسی در گفت‌وگو' : 'در انتظار اجرا')}</dd></div>}
        </dl>
      </div>
      <Button size="small" aria-haspopup="dialog" aria-describedby={titleId}
        onClick={event => onDetails(event.currentTarget)}>مشاهده جزئیات</Button>
    </li>
  )
}
