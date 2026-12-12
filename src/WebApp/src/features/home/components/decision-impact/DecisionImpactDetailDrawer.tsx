import { Button, Collapse, Drawer, Timeline } from 'antd'
import { lazy, Suspense, useState } from 'react'
import type { KeyboardEvent, ReactNode } from 'react'
import { fullDate } from '../../../../shared/design-system/patterns/reference-date-format'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { HomeReadNotice } from '../../HomeReadNotice'
import { useHomeRead } from '../../use-home-read'
import { comparisonLabels } from '../../senior/home-decisions'
import { ActionDateTime } from '../action-tracking/ActionItem'
import { ImpactChange, ImpactKpiComparison, ImpactOutcomeLabel, ImpactValue, missingValue, targetAchievementLabels } from './DecisionImpactItem'
import type { Condition, CriterionStatus, DecisionImpactEntry } from './DecisionImpactItem'

const DecisionImpactChart = lazy(() => import('./DecisionImpactChart'))

const guardrailLabels: Record<CriterionStatus, string> = {
  met: 'رعایت شد',
  unmet: 'نقض شد',
  pending: 'در انتظار سنجش',
  unavailable: 'نامشخص',
}

function ImpactDate({ date }: { date: string }) {
  if (date.includes('T')) return <ActionDateTime value={date} />
  return <time dateTime={date}>{fullDate(date)}</time>
}

function DateWindow({ window }: { window: DecisionImpactEntry['measurement']['baselineWindow'] }) {
  return window ? <><ImpactDate date={window.from} /> تا <ImpactDate date={window.to} /></> : missingValue
}

const methods: Record<string, string> = {
  before_after: 'مقایسهٔ قبل و بعد', workload_normalized: 'تعدیل بر اساس حجم کار', comparable_case: 'مورد قابل مقایسه',
}
const coverageLabels: Record<string, string> = {
  complete_through_cutoff: 'کامل تا تاریخ مرجع', partial: 'بخشی از داده‌ها موجود است', unavailable: missingValue,
}

function ImpactCondition({ condition, unit }: { condition: Condition | null; unit: string | null }) {
  return condition ? <>{comparisonLabels[condition.operator]} <ImpactValue value={condition.threshold} unit={unit} /></> : missingValue
}

function DetailFields({ fields }: { fields: readonly (readonly [label: string, value: ReactNode])[] }) {
  return (
    <dl className="hm-impact-drawer__fields">
      {fields.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value ?? missingValue}</dd></div>)}
    </dl>
  )
}

function wrapDrawerFocus(event: KeyboardEvent<HTMLDivElement>) {
  if (event.key !== 'Tab') return

  const controls = event.currentTarget.querySelectorAll<HTMLElement>(
    'a[href], button:not(:disabled), summary, [role="button"][tabindex="0"]',
  )
  const first = controls[0]
  const last = controls[controls.length - 1]
  const from = event.shiftKey ? first : last
  const to = event.shiftKey ? last : first

  if (event.target === from && to) {
    event.preventDefault()
    to.focus()
  }
}

export function DecisionImpactDetailDrawer({ decision, open, onClose, onClosed, loadDetails }: {
  decision: DecisionImpactEntry
  open: boolean
  onClose: () => void
  onClosed: () => void
  loadDetails?: (decision: DecisionImpactEntry, assessmentId: string | undefined, signal: AbortSignal) => Promise<DecisionImpactEntry>
}) {
  return (
    <Drawer className="hm-impact-drawer" title="جزئیات اثربخشی تصمیم" placement="left" size="min(36rem, 100vw)"
      open={open} onClose={onClose} onKeyDown={wrapDrawerFocus} focusable={{ focusTriggerAfterClose: false }}
      afterOpenChange={visible => { if (!visible) onClosed() }}
      closable={{ 'aria-label': 'بستن جزئیات اثربخشی تصمیم' }}>
      {open && (loadDetails ? <ConnectedImpactDetails decision={decision} loadDetails={loadDetails} /> :
        <ImpactDetails decision={decision} />)}
    </Drawer>
  )
}

function ConnectedImpactDetails({ decision, loadDetails }: {
  decision: DecisionImpactEntry
  loadDetails: NonNullable<Parameters<typeof DecisionImpactDetailDrawer>[0]['loadDetails']>
}) {
  const [selection, setSelection] = useState<string>()
  const initial = useHomeRead(decision.id, signal => loadDetails(decision, decision.latestAssessmentId, signal))
  const version = useHomeRead(selection ?? null, signal => loadDetails(decision, selection, signal))
  if (initial.kind !== 'ready') return <HomeReadNotice read={initial} />
  const selected = selection === undefined ? initial : version
  const active = selected.kind === 'ready' ? selected.value : initial.value
  if (active.measurementState === 'withheld') return <PanelState kind="warning" title="دسترسی به ارزیابی محدود است" />
  return <ImpactDetails decision={active} history={initial.value.history}
    selectedId={selection ?? initial.value.assessmentId}
    onSelect={id => setSelection(id === initial.value.assessmentId ? undefined : id)}
    state={selected.kind !== 'ready' ? <HomeReadNotice read={selected} /> : undefined} />
}

function ImpactDetails({ decision, history = decision.history, selectedId, onSelect, state }: {
  decision: DecisionImpactEntry
  history?: DecisionImpactEntry['history']
  selectedId?: string
  onSelect?: (id: string) => void
  state?: ReactNode
}) {
  const { kpi, guardrail, measurement, methodology } = decision
  const assessmentState = decision.availability === 'withheld' ?
    <PanelState kind="warning" title="دسترسی به این نسخه محدود است" /> :
    selectedId !== undefined && decision.assessmentId === undefined && decision.availability === 'unavailable' ?
      <PanelState kind="empty" title="این نسخهٔ ارزیابی در دسترس نیست" /> : undefined
  const detailState = state ?? assessmentState
  return (
    <Collapse key={decision.id} size="small" defaultActiveKey={['overview']} destroyOnHidden expandIconPlacement="end" items={[
      {
        key: 'overview',
        label: 'نمای کلی تصمیم',
        children: detailState ?? <DetailFields fields={[
          ['تصمیم', decision.title],
          ['شناسهٔ تصمیم', <bdi dir="ltr">{decision.id}</bdi>],
          ['دامنهٔ سازمانی', decision.scope],
          ['وضعیت فعلی', <ImpactOutcomeLabel outcome={decision.outcome} />],
          ...(decision.recordedOutcome ? [['نتیجهٔ ارزیابی ثبت‌شده', <ImpactOutcomeLabel outcome={decision.recordedOutcome} />] as const] : []),
          ['وضعیت اجرا', decision.execution === 'Executed' ? 'انجام‌شده' : decision.execution === 'InProgress' ? 'در انتظار اجرا' : null],
          ['آغاز سنجش', measurement.start ? <ImpactDate date={measurement.start} /> : 'سنجش آغاز نشده است'],
          ['دورهٔ سنجش', measurement.period],
          ['آخرین ارزیابی', measurement.latest ? <ImpactDate date={measurement.latest} /> : 'هنوز ثبت نشده است'],
          ...(decision.assessmentId ? [['شناسهٔ ارزیابی', <bdi dir="ltr">{decision.assessmentId}</bdi>] as const] : []),
          ...(decision.assessmentSnapshotId ? [['شناسهٔ نسخهٔ داده', <bdi dir="ltr">{decision.assessmentSnapshotId}</bdi>] as const] : []),
        ]} />,
      },
      {
        key: 'kpi',
        label: 'مقایسهٔ عملکرد شاخص هدف',
        children: detailState ?? <div className="hm-impact-drawer__group">
          <p className="hm-impact-drawer__kpi-name">{kpi.name ?? missingValue}</p>
          <ImpactKpiComparison kpi={kpi} variant="drawer" />
          {(decision.assessmentId || !decision.measurementState) && (
            <Suspense fallback={<p role="status" className="hm-impact-drawer__note">در حال آماده‌سازی نمودار</p>}>
              <DecisionImpactChart kpi={kpi} measurementStart={measurement.start} />
            </Suspense>
          )}
          <DetailFields fields={[
            ...(kpi.id ? [['شناسهٔ شاخص', <bdi>{kpi.id}</bdi>] as const] : []),
            ['تغییر مشاهده‌شده', <ImpactChange change={kpi.change} />],
            ['جهت مطلوب', kpi.direction === 'higher' ? 'افزایش مقدار شاخص' : kpi.direction === 'lower' ? 'کاهش مقدار شاخص' : null],
            ['تحقق هدف', targetAchievementLabels[kpi.achievement]],
          ]} />
        </div>,
      },
      {
        key: 'criteria',
        label: 'معیار موفقیت و شاخص محافظ',
        children: detailState ?? <DetailFields fields={[
          ['نتیجهٔ ارزیابی', <ImpactOutcomeLabel outcome={decision.recordedOutcome ?? decision.outcome} />],
          ['شرط هدف', <ImpactCondition condition={kpi.target} unit={kpi.unit} />],
          ['مقدار مشاهده‌شدهٔ شاخص هدف', <ImpactValue value={kpi.observed} unit={kpi.unit} />],
          ['تحقق هدف', targetAchievementLabels[kpi.achievement]],
          ['شاخص محافظ', guardrail?.name],
          ['شرط شاخص محافظ', guardrail && <ImpactCondition condition={guardrail.condition} unit={guardrail.unit} />],
          ['مقدار مشاهده‌شدهٔ شاخص محافظ', guardrail && <ImpactValue value={guardrail.observed} unit={guardrail.unit} />],
          ...(guardrail?.observedOn ? [['تاریخ مشاهدهٔ شاخص محافظ', <ImpactDate date={guardrail.observedOn} />] as const] : []),
          ['رعایت شرط محافظ', guardrail && guardrailLabels[guardrail.compliance]],
        ]} />,
      },
      {
        key: 'method',
        label: 'روش ارزیابی، شواهد و محدودیت‌ها',
        children: detailState ?? <DetailFields fields={[
          ['بازهٔ پایه', <DateWindow window={measurement.baselineWindow} />],
          ['بازهٔ پس از اجرا', <DateWindow window={measurement.postWindow} />],
          ['روش ارزیابی', methodology?.method ? methods[methodology.method] ?? methodology.method : null],
          ['شواهد پشتیبان', methodology?.evidence],
          ['پوشش داده', methodology?.coverage ? coverageLabels[methodology.coverage] ?? methodology.coverage : null],
          ['محدودیت‌ها', methodology?.limitations],
          ['امکان تفکیک اثر', methodology?.isolation],
          ...(decision.measurementState ? [
            ['اثر برآوردشدهٔ تصمیم', <ImpactChange change={methodology?.estimatedEffect ?? null} />] as const,
            ['اطمینان برآورد', methodology?.confidence] as const,
            ['فرض‌ها', methodology?.assumptions?.join('، ') || null] as const,
            ['عوامل مداخله‌گر', methodology?.confounders?.length ? <ul>
              {methodology.confounders.map((item, index) => <li key={`${item.kind}-${index}`}>
                <bdi>{item.kind}</bdi> · {item.withheld ? 'دسترسی محدود است' : item.reference ?? missingValue}
              </li>)}
            </ul> : null] as const,
          ] : []),
        ]} />,
      },
      {
        key: 'history',
        label: 'سابقهٔ ارزیابی',
        children: history.length > 0 ? <>
          {detailState}
          {decision.historyCoverage === 'bounded' && <p>فقط ارزیابی‌های اخیر در فهرست نمایش داده می‌شود.</p>}
          <Timeline className="hm-impact-drawer__timeline" aria-label="ارزیابی‌های ثبت‌شده"
            items={history.map(({ id, snapshotId, date, recordedAt, outcome, observed, explanation }) => ({
              key: id ?? `${date}-${outcome}`,
              color: 'var(--didrah-color-text-muted)',
              content: <div className="hm-impact-drawer__event">
                <div>
                  <ImpactOutcomeLabel outcome={outcome} />
                  <ImpactDate date={date} />
                  {observed !== null && <span><ImpactValue value={observed} unit={kpi.unit} /></span>}
                  {id && onSelect && <Button size="small" aria-pressed={id === selectedId}
                    aria-label={`مشاهدهٔ ارزیابی ${fullDate(date)}، نسخهٔ ${snapshotId}`}
                    onClick={() => onSelect(id)}>{id === selectedId ? 'نسخهٔ انتخاب‌شده' : 'مشاهدهٔ نسخه'}</Button>}
                </div>
                {recordedAt && <small>زمان ثبت: <ImpactDate date={recordedAt} /></small>}
                {snapshotId && <small>نسخهٔ داده: <bdi dir="ltr">{snapshotId}</bdi></small>}
                {explanation && <p>{explanation}</p>}
              </div>,
            }))} />
        </> : <p className="hm-impact-drawer__note">هنوز ارزیابی ثبت نشده است.</p>,
      },
    ]} />
  )
}
