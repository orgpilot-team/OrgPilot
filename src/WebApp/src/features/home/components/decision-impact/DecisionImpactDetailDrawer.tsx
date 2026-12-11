import { Collapse, Drawer, Timeline } from 'antd'
import { lazy, Suspense } from 'react'
import type { KeyboardEvent, ReactNode } from 'react'
import { fullDate } from '../../../../shared/design-system/patterns/reference-date-format'
import { ImpactChange, ImpactKpiComparison, ImpactOutcomeLabel, ImpactValue, missingValue, targetAchievementLabels } from './DecisionImpactItem'
import type { CriterionStatus, DecisionImpactEntry } from './DecisionImpactItem'

const DecisionImpactChart = lazy(() => import('./DecisionImpactChart'))

const guardrailLabels: Record<CriterionStatus, string> = {
  met: 'رعایت شد',
  unmet: 'نقض شد',
  pending: 'در انتظار سنجش',
  unavailable: 'نامشخص',
}

function ImpactDate({ date }: { date: string }) {
  return <time dateTime={date}>{fullDate(date)}</time>
}

function DateWindow({ window }: { window: DecisionImpactEntry['measurement']['baselineWindow'] }) {
  return window ? <><ImpactDate date={window.from} /> تا <ImpactDate date={window.to} /></> : missingValue
}

function DetailFields({ fields }: { fields: readonly (readonly [label: string, value: ReactNode])[] }) {
  return (
    <dl className="hm-impact-drawer__fields">
      {fields.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
    </dl>
  )
}

function wrapDrawerFocus(event: KeyboardEvent<HTMLDivElement>) {
  if (event.key !== 'Tab') return

  const controls = event.currentTarget.querySelectorAll<HTMLElement>('button:not(:disabled), [role="button"][tabindex="0"]')
  const first = controls[0]
  const last = controls[controls.length - 1]
  const from = event.shiftKey ? first : last
  const to = event.shiftKey ? last : first

  if (event.target === from && to) {
    event.preventDefault()
    to.focus()
  }
}

export function DecisionImpactDetailDrawer({ decision, open, onClose, onClosed }: {
  decision: DecisionImpactEntry
  open: boolean
  onClose: () => void
  onClosed: () => void
}) {
  const { kpi, guardrail, measurement, methodology, history } = decision

  return (
    <Drawer className="hm-impact-drawer" title="جزئیات اثربخشی تصمیم" placement="left" size="min(36rem, 100vw)"
      open={open} onClose={onClose} onKeyDown={wrapDrawerFocus} focusable={{ focusTriggerAfterClose: false }}
      afterOpenChange={visible => { if (!visible) onClosed() }}
      closable={{ 'aria-label': 'بستن جزئیات اثربخشی تصمیم' }}>
      <Collapse key={decision.id} size="small" defaultActiveKey={['overview']} destroyOnHidden expandIconPlacement="end" items={[
        {
          key: 'overview',
          label: 'نمای کلی تصمیم',
          children: <DetailFields fields={[
            ['تصمیم', decision.title],
            ['شناسهٔ تصمیم', <bdi dir="ltr">{decision.id}</bdi>],
            ['دامنهٔ سازمانی', decision.scope],
            ['نتیجهٔ ارزیابی', <ImpactOutcomeLabel outcome={decision.outcome} />],
            ['وضعیت اجرا', decision.execution === 'Executed' ? 'انجام‌شده' : 'در حال انجام'],
            ['آغاز سنجش', measurement.start ? <ImpactDate date={measurement.start} /> : 'سنجش آغاز نشده است'],
            ['دورهٔ سنجش', measurement.period],
            ['آخرین ارزیابی', measurement.latest ? <ImpactDate date={measurement.latest} /> : 'هنوز ثبت نشده است'],
          ]} />,
        },
        {
          key: 'kpi',
          label: 'مقایسهٔ عملکرد شاخص هدف',
          children: <div className="hm-impact-drawer__group">
            <p className="hm-impact-drawer__kpi-name">{kpi.name}</p>
            <ImpactKpiComparison kpi={kpi} variant="drawer" />
            {open && (
              <Suspense fallback={<p role="status" className="hm-impact-drawer__note">در حال آماده‌سازی نمودار</p>}>
                <DecisionImpactChart kpi={kpi} measurementStart={measurement.start} />
              </Suspense>
            )}
            <DetailFields fields={[
              ['تغییر مشاهده‌شده', <ImpactChange change={kpi.change} />],
              ['جهت مطلوب', kpi.direction === 'higher' ? 'افزایش مقدار شاخص' : 'کاهش مقدار شاخص'],
              ['تحقق هدف', targetAchievementLabels[kpi.achievement]],
            ]} />
          </div>,
        },
        {
          key: 'criteria',
          label: 'معیار موفقیت و شاخص محافظ',
          children: <DetailFields fields={[
            ['نتیجهٔ ارزیابی', <ImpactOutcomeLabel outcome={decision.outcome} />],
            ['شرط هدف', <>{kpi.target.operator === 'atLeast' ? 'حداقل' : 'حداکثر'} <ImpactValue value={kpi.target.threshold} unit={kpi.unit} /></>],
            ['مقدار مشاهده‌شدهٔ شاخص هدف', <ImpactValue value={kpi.observed} unit={kpi.unit} />],
            ['تحقق هدف', targetAchievementLabels[kpi.achievement]],
            ['شاخص محافظ', guardrail.name],
            ['شرط شاخص محافظ', <>{guardrail.condition.operator === 'atLeast' ? 'حداقل' : 'حداکثر'} <ImpactValue value={guardrail.condition.threshold} unit={guardrail.unit} /></>],
            ['مقدار مشاهده‌شدهٔ شاخص محافظ', <ImpactValue value={guardrail.observed} unit={guardrail.unit} />],
            ['رعایت شرط محافظ', guardrailLabels[guardrail.compliance]],
          ]} />,
        },
        {
          key: 'method',
          label: 'روش ارزیابی، شواهد و محدودیت‌ها',
          children: <DetailFields fields={[
            ['بازهٔ پایه', <DateWindow window={measurement.baselineWindow} />],
            ['بازهٔ پس از اجرا', <DateWindow window={measurement.postWindow} />],
            ['روش ارزیابی', methodology.method],
            ['شواهد پشتیبان', methodology.evidence],
            ['پوشش داده', methodology.coverage],
            ['محدودیت‌ها', methodology.limitations],
            ['امکان تفکیک اثر', methodology.isolation],
          ]} />,
        },
        {
          key: 'history',
          label: 'سابقهٔ ارزیابی',
          children: history.length > 0 ? (
            <Timeline className="hm-impact-drawer__timeline" aria-label="ارزیابی‌های ثبت‌شده"
              items={history.map(({ date, outcome, observed, explanation }) => ({
                key: `${date}-${outcome}`,
                color: 'var(--didrah-color-text-muted)',
                content: <div className="hm-impact-drawer__event">
                  <div>
                    <ImpactOutcomeLabel outcome={outcome} />
                    <ImpactDate date={date} />
                    {observed !== null && <span><ImpactValue value={observed} unit={kpi.unit} /></span>}
                  </div>
                  <p>{explanation}</p>
                </div>,
              }))} />
          ) : <p className="hm-impact-drawer__note">هنوز ارزیابی ثبت نشده است.</p>,
        },
      ]} />
    </Drawer>
  )
}
