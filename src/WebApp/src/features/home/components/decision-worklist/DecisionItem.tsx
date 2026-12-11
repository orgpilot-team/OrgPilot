import { CheckCircleOutlined, ClockCircleOutlined, CloseCircleOutlined, EditOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useId } from 'react'

export const decisionStatus = {
  Pending: { label: 'در انتظار بررسی', icon: ClockCircleOutlined },
  RevisionRequested: { label: 'نیازمند اصلاح', icon: EditOutlined },
  Confirmed: { label: 'تأییدشده', icon: CheckCircleOutlined },
  Rejected: { label: 'ردشده', icon: CloseCircleOutlined },
}

export type DecisionStatus = keyof typeof decisionStatus

export type DecisionWorklistEntry = {
  id: string
  title: string
  status: DecisionStatus
  scope: string
  proposer: string
  source: string
  deadline: string
  createdOn?: string
  problem: string
  selectedOption: string
  rationale: string
  impact: { estimate: string; cost: string; risks: string; confidence: string }
  execution: {
    owner: string
    targetKpi: string
    targetCondition: string
    guardrail: string
    measurementPeriod: string
    plan: string
  }
  evidence: { kpis: readonly string[]; signals: readonly string[]; supporting: string; reference: string }
  history: readonly { date: string; event: string; version?: number; status?: DecisionStatus; detail?: string }[]
}

const dateFormat = new Intl.DateTimeFormat('fa-IR', { dateStyle: 'medium', timeZone: 'UTC' })

export function DecisionDate({ date }: { date: string }) {
  return <time dateTime={date}>{dateFormat.format(new Date(date))}</time>
}

export function DecisionStatusLabel({ status }: { status: DecisionStatus }) {
  const { icon: Icon, label } = decisionStatus[status]
  return <span className="hm-decisions__status" data-status={status}><Icon aria-hidden="true" />{label}</span>
}

export function DecisionItem({ decision, onDetails }: {
  decision: DecisionWorklistEntry
  onDetails: (trigger: HTMLElement) => void
}) {
  const titleId = useId()

  return (
    <li className="hm-decisions__item" data-status={decision.status}>
      <div className="hm-decisions__item-copy">
        <div className="hm-decisions__item-heading">
          <h3 id={titleId}>{decision.title}</h3>
          <DecisionStatusLabel status={decision.status} />
        </div>
        <dl className="hm-decisions__item-meta">
          <div><dt>دامنه</dt><dd>{decision.scope}</dd></div>
          <div><dt>پیشنهاددهنده</dt><dd>{decision.proposer}</dd></div>
          <div><dt>منبع</dt><dd>{decision.source}</dd></div>
          <div><dt>مهلت</dt><dd><DecisionDate date={decision.deadline} /></dd></div>
          <div><dt>شناسه</dt><dd><bdi dir="ltr">{decision.id}</bdi></dd></div>
        </dl>
      </div>
      <Button size="small" aria-haspopup="dialog" aria-describedby={titleId}
        onClick={event => onDetails(event.currentTarget)}>مشاهده جزئیات</Button>
    </li>
  )
}
