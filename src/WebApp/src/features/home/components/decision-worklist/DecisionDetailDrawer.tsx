import { Button, Collapse, Drawer } from 'antd'
import type { ReactNode } from 'react'
import { useId } from 'react'
import { DecisionDate, DecisionStatusLabel } from './DecisionItem'
import type { DecisionWorklistEntry } from './DecisionItem'

function DetailFields({ fields }: { fields: readonly (readonly [label: string, value: ReactNode])[] }) {
  return (
    <dl className="hm-decision-drawer__fields">
      {fields.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
    </dl>
  )
}

const formatVersion = new Intl.NumberFormat('fa-IR')

export function DecisionDetailDrawer({ decision, open, onClose, onClosed }: {
  decision: DecisionWorklistEntry
  open: boolean
  onClose: () => void
  onClosed: () => void
}) {
  const assistantDescriptionId = useId()
  const { impact, execution, evidence, history } = decision
  const needsReview = decision.status === 'Pending' || decision.status === 'RevisionRequested'

  return (
    <Drawer className="hm-decision-drawer" title="جزئیات تصمیم" placement="left" size="min(36rem, 100vw)"
      open={open} onClose={onClose} focusable={{ focusTriggerAfterClose: false }}
      afterOpenChange={visible => { if (!visible) onClosed() }}
      closable={{ 'aria-label': 'بستن جزئیات تصمیم' }}
      footer={(
        <div className="hm-decision-drawer__assistant">
          <Button disabled aria-describedby={assistantDescriptionId}>
            {needsReview ? 'ادامه بررسی در دستیار' : 'مشاهده در دستیار'}
          </Button>
          <span id={assistantDescriptionId}>ارتباط با دستیار هنوز در دسترس نیست.</span>
        </div>
      )}>
      <Collapse key={decision.id} size="small" defaultActiveKey={['overview']} expandIconPlacement="end" items={[
        {
          key: 'overview',
          label: 'نمای کلی تصمیم',
          children: <DetailFields fields={[
            ['عنوان', decision.title],
            ['شناسه', <bdi dir="ltr">{decision.id}</bdi>],
            ['وضعیت', <DecisionStatusLabel status={decision.status} />],
            ['دامنهٔ سازمانی', decision.scope],
            ['مدیر پیشنهاددهنده', decision.proposer],
            ['منبع تصمیم', decision.source],
            ...(decision.createdOn ? [['تاریخ ایجاد', <DecisionDate date={decision.createdOn} />] as const] : []),
          ]} />,
        },
        {
          key: 'choice',
          label: 'مسئله و تصمیم منتخب',
          children: <DetailFields fields={[
            ['مسئلهٔ اولیه', decision.problem],
            ['گزینهٔ منتخب', decision.selectedOption],
            ['دلیل انتخاب', decision.rationale],
          ]} />,
        },
        {
          key: 'impact',
          label: 'اثر مورد انتظار و ریسک‌ها',
          children: <DetailFields fields={[
            ['اثر برآوردشده', impact.estimate],
            ['هزینهٔ اجرا', impact.cost],
            ['ریسک‌ها', impact.risks],
            ['سطح اطمینان', impact.confidence],
          ]} />,
        },
        {
          key: 'execution',
          label: 'اجرا و معیارهای موفقیت',
          children: <DetailFields fields={[
            ['مسئول اجرا', execution.owner],
            ['مهلت', <DecisionDate date={decision.deadline} />],
            ['شاخص هدف', execution.targetKpi],
            ['شرط و مقدار هدف', execution.targetCondition],
            ['شاخص و شرط محافظ', execution.guardrail],
            ['دورهٔ سنجش', execution.measurementPeriod],
            ['خلاصهٔ برنامهٔ اجرا', execution.plan],
          ]} />,
        },
        {
          key: 'evidence',
          label: 'شواهد پشتیبان',
          children: <DetailFields fields={[
            ['شاخص‌های مرتبط', evidence.kpis.join('، ')],
            ['سیگنال‌های مرتبط', evidence.signals.join('، ')],
            ['شواهد', evidence.supporting],
            ['مرجع منبع', evidence.reference],
          ]} />,
        },
        {
          key: 'history',
          label: 'سابقهٔ تصمیم',
          children: (
            <ol className="hm-decision-drawer__history" role="list">
              {history.map(({ date, event, version, status, detail }) => (
                <li key={`${date}-${event}`}>
                  <div>
                    <strong>{event}</strong>
                    <DecisionDate date={date} />
                    {version !== undefined && <span>نسخهٔ {formatVersion.format(version)}</span>}
                    {status && <DecisionStatusLabel status={status} />}
                  </div>
                  {detail && <p>{detail}</p>}
                </li>
              ))}
            </ol>
          ),
        },
      ]} />
    </Drawer>
  )
}
