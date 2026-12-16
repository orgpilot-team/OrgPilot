import { useAssistantPanel } from '../../../../app/shell/assistant-panel-context'
import { Button, Collapse, Drawer } from 'antd'
import type { ReactNode } from 'react'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { DecisionDate, DecisionStatusLabel, decisionUnavailable, decisionWithheld } from './DecisionItem'
import type { DecisionWorklistEntry } from './DecisionItem'

function DetailFields({ fields }: { fields: readonly (readonly [label: string, value: ReactNode])[] }) {
  return (
    <dl className="hm-decision-drawer__fields">
      {fields.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value ?? decisionUnavailable}</dd></div>)}
    </dl>
  )
}

const formatVersion = new Intl.NumberFormat('fa-IR')

function ConversationLink({ id, close, pending }: { id: string; close: () => void; pending: boolean }) {
  const { openAssistant } = useAssistantPanel()
  return <Button onClick={() => {
    close()
    openAssistant(pending ? undefined : new URLSearchParams({conversation:id,scope:'ORG'}))
  }}>مشاهدهٔ گفت‌وگو</Button>
}

export function DecisionDetailDrawer({ decision, state, open, onClose, onClosed }: {
  decision?: DecisionWorklistEntry
  state?: ReactNode
  open: boolean
  onClose: () => void
  onClosed: () => void
}) {
  return (
    <Drawer className="hm-decision-drawer" title="جزئیات تصمیم" placement="left" size="min(36rem, 100vw)"
      open={open} onClose={onClose} focusable={{ focusTriggerAfterClose: false }}
      afterOpenChange={visible => { if (!visible) onClosed() }}
      closable={{ 'aria-label': 'بستن جزئیات تصمیم' }}>
      {decision?.conversationId && <ConversationLink pending={decision.status === 'Pending'} id={decision.conversationId} close={onClose} />}
      {state ?? (decision && <DecisionDetails decision={decision} />)}
    </Drawer>
  )
}

function DecisionDetails({ decision }: { decision: DecisionWorklistEntry }) {
  const { impact, execution, evidence, history } = decision
  return (
    <Collapse key={decision.id} size="small" defaultActiveKey={['overview']} expandIconPlacement="end" items={[
      {
        key: 'overview',
        label: 'نمای کلی تصمیم',
        children: <DetailFields fields={[
          ['عنوان', decision.title],
          ...(decision.conversationId ? [['پیگیری', decision.reviewStatus ?? (decision.status === 'Pending' ? 'پیشنهاد در گفت‌وگو منتظر تأیید شماست.' : 'در انتظار اجرا و سنجش اثر')], [decision.reviewStatus ? 'مسئول بررسی' : 'مسئول پیشنهادی', 'مدیر پشتیبانی']] as const : []),
          ['وضعیت', <DecisionStatusLabel status={decision.status} />],
          ['دامنهٔ سازمانی', decision.withheld ? decisionWithheld : decision.scope],
          ['مدیر پیشنهاددهنده', decision.withheld ? decisionWithheld : decision.proposer],
          ['منبع تصمیم', decision.withheld ? decisionWithheld : decision.source],
          ...(decision.createdOn ? [['تاریخ ایجاد', <DecisionDate date={decision.createdOn} />] as const] : []),
        ]} />,
      },
      ...(!decision.withheld ? [{
        key: 'choice',
        label: 'مسئله و تصمیم منتخب',
        children: <DetailFields fields={[
          ['مسئلهٔ اولیه', decision.problem],
          ['گزینهٔ منتخب', decision.selectedOption],
          ['دلیل انتخاب', decision.rationale],
        ]} />,
      }, {
        key: 'impact',
        label: 'اثر مورد انتظار و ریسک‌ها',
        children: <DetailFields fields={[
          ['اثر برآوردشده', impact.estimate],
          ['هزینهٔ اجرا', impact.cost],
          ['ریسک‌ها', impact.risks],
          ['سطح اطمینان', impact.confidence],
        ]} />,
      }] : []),
      {
        key: 'execution',
        label: 'اجرا و معیارهای موفقیت',
        children: <DetailFields fields={[
          ['مسئول اجرا', execution.owner],
          [(decision.conversationId && !decision.reviewStatus ? 'مهلت پیشنهادی' : 'مهلت'), <DecisionDate date={decision.deadline} />],
          ['شاخص هدف', execution.targetKpi],
          ['شرط و مقدار هدف', execution.targetCondition],
          ['شاخص و شرط محافظ', execution.guardrail],
          ['دورهٔ سنجش', execution.measurementPeriod],
          ['خلاصهٔ برنامهٔ اجرا', execution.tasks ? <>
            {execution.planCoverage === 'partial' && <p>{decisionWithheld}</p>}
            <p>تعداد اقدامات قابل مشاهده: {formatVersion.format(Number(execution.visibleTaskCount))}</p>
            {execution.tasks.length > 0 && <ul>{execution.tasks.map(task => <li key={task.id}>
              {task.action} · <bdi>{task.assignee}</bdi> · <bdi>{task.scope}</bdi> · <DecisionDate date={task.deadline} />
            </li>)}</ul>}
          </> : execution.plan],
        ]} />,
      },
      ...(!decision.withheld ? [{
        key: 'evidence',
        label: 'شواهد پشتیبان',
        children: <DetailFields fields={[
          ['شاخص‌های مرتبط', evidence.kpis.join('، ') || null],
          ['سیگنال‌های مرتبط', evidence.signals.join('، ') || null],
          ['شواهد', evidence.availability === 'withheld' ? decisionWithheld : evidence.supporting],
          ['مرجع منبع', evidence.availability === 'withheld' ? decisionWithheld : evidence.reference],
          ...(evidence.reportId ? [['شناسهٔ گزارش', <bdi dir="ltr">{evidence.reportId}</bdi>] as const] : []),
          ...(evidence.reportVersionRef ? [['مرجع دقیق نسخهٔ گزارش', <bdi dir="ltr">{evidence.reportVersionRef}</bdi>] as const] : []),
          ...(evidence.documentRef ? [['مرجع سند', <bdi dir="ltr">{evidence.documentRef}</bdi>] as const] : []),
          ...(evidence.fragments?.length ? [['بخش‌های سند', evidence.fragments.join('، ')] as const] : []),
        ]} />,
      }] : []),
      {
        key: 'history',
        label: 'سابقهٔ تصمیم',
        children: history.length > 0 ? <>
          {decision.historyCoverage === 'partial' && <p>بخشی از سابقه در دسترس است.</p>}
          <ol className="hm-decision-drawer__history" role="list">
            {history.map(({ id, date, event, version, status, detail, actor }) => (
              <li key={id ?? `${date}-${event}`}>
                <div>
                  {event && <strong>{event}</strong>}
                  <DecisionDate date={date} />
                  {version !== undefined && <span>نسخهٔ {formatVersion.format(Number(version))}</span>}
                  {status && <DecisionStatusLabel status={status} />}
                  {actor && <bdi>{actor}</bdi>}
                </div>
                {detail && <p>{detail}</p>}
              </li>
            ))}
          </ol>
        </> : <PanelState kind="empty" title={decision.historyCoverage === 'withheld'
          ? decisionWithheld : 'سابقهٔ تصمیم در دسترس نیست'} />,
      },
    ]} />
  )
}
