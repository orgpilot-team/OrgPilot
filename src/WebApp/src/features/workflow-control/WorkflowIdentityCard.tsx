import { useId } from 'react'
import logistics from './assets/process-identity/logistics.webp'
import support from './assets/process-identity/support.webp'
import agreement from './assets/process-identity/agreement.webp'
import { WorkflowSlaRadial, availabilityLabels, formatPercentage } from './WorkflowSlaRadial'
import type { CalculationWindow, Workflow, WorkflowSnapshot } from './workflow-control-model'
import { stageBottleneck, stageSla, workflowHeadline } from './workflow-presentation'

const countFormat = new Intl.NumberFormat('fa-IR')
const listFormat = new Intl.ListFormat('fa-IR')

function FeatheredDivider({ vertical = false }: { vertical?: boolean }) {
  const id = useId()

  return (
    <svg className={`workflow-identity__divider${vertical ? ' workflow-identity__divider--vertical' : ''}`}
      viewBox={vertical ? '0 0 1 150' : '0 0 150 1'} preserveAspectRatio="none" aria-hidden="true" focusable="false">
      <defs>
        <linearGradient id={id} x2={vertical ? '0%' : '100%'} y2={vertical ? '100%' : '0%'}>
          <stop stopColor="currentColor" stopOpacity="0" />
          <stop offset=".5" stopColor="currentColor" stopOpacity={vertical ? '.46' : '.37'} />
          <stop offset="1" stopColor="currentColor" stopOpacity="0" />
        </linearGradient>
      </defs>
      <path d={vertical ? 'M.5 0 1 75 .5 150 0 75Z' : 'M0 .5 75 0 150 .5 75 1Z'} fill={`url(#${id})`} />
    </svg>
  )
}

function WindowLabel({ window }: { window: CalculationWindow }) {
  return window.kind === 'day' ? (
    <time dateTime={window.endDate}>روزانه</time>
  ) : (
    <span>هفت‌روزه</span>
  )
}

function WorkflowSummary({ workflow, headline, freshness, snapshot }: {
  snapshot: WorkflowSnapshot
  workflow: Workflow
  headline: ReturnType<typeof workflowHeadline>
  freshness: WorkflowSnapshot['freshness']
}) {
  const { kpi, bottleneckCount } = headline
  const value = kpi.value.value
  const performance = value === null ? `پایبندی به SLA · ${availabilityLabels[kpi.value.availability]}.`
    : kpi.targetRelation === 'at' ? 'عملکرد به هدف رسیده است.'
    : kpi.targetRelation === 'below' ? 'عملکرد پایین‌تر از هدف است.'
    : kpi.targetRelation === 'above' ? 'عملکرد بالاتر از هدف است.' : ''
  const bottlenecks = workflow.stages.filter((stage) => stageBottleneck(stage) === 'detected')
  const stagesWithBottlenecks = bottlenecks.length ? listFormat.format(bottlenecks.map(({ label }) => label)) : null
  const first = workflow.id === 'WF2' && workflow.stages.find(stage => stage.id === 'WF2.1')
  const response = first ? stageSla(snapshot, first) : undefined
  const isPartial = [workflow.availability, kpi.value.availability, bottleneckCount.availability].includes('partial')
  const isStale = [freshness, workflow.freshness, kpi.value.freshness, bottleneckCount.freshness].includes('stale')

  return (
    <p className="workflow-identity__summary">
      {performance}
      {response?.value != null && <> پاسخ اول در مهلت مقرر در {formatPercentage(response.value)} از موارد قابل سنجش.</>}
      {stagesWithBottlenecks && <> گلوگاه در {stagesWithBottlenecks}.</>}
      {(isPartial || response?.availability === 'partial' || isStale) && (
        <span className="workflow-identity__quality">
          {(isPartial || response?.availability === 'partial') && availabilityLabels.partial}{isPartial && isStale && ' · '}
          {isStale && 'داده به‌روز نیست'}
        </span>
      )}
    </p>
  )
}

export function WorkflowIdentityCard({ snapshot, workflow, onInvestigate }: {
  snapshot: WorkflowSnapshot
  workflow: Workflow
  onInvestigate: () => void
}) {
  const { id } = workflow
  const headline = workflowHeadline(snapshot, workflow)
  const { kpi, window, bottleneckCount } = headline
  const featured = id === 'WF1'
  const titleId = useId()
  const artwork = featured ? logistics : id === 'WF2' ? support : agreement
  const steps = featured ? ['ثبت و پرداخت', 'جمع‌آوری', 'ارسال', 'تحویل', 'پیگیری']
    : id === 'WF2' ? ['پاسخ اول', 'بازرسی', 'حل'] : ['تماس اول', 'احراز', 'پیشنهاد', 'قرارداد']
  const title = id === 'WF3' ? 'سرنخ تا قرارداد' : workflow.label
  const count = bottleneckCount.value
  const bottleneckLabel = count === null ? availabilityLabels[bottleneckCount.availability]
    : count === 0 && bottleneckCount.availability === 'available' ? 'بدون گلوگاه'
    : `${countFormat.format(count)} گلوگاه`

  return (
    <article className="workflow-identity" data-workflow={id} data-featured={featured} aria-labelledby={titleId}>
      <div className="workflow-identity__layout">
        <header className="workflow-identity__header">
          {featured && <p className="workflow-identity__featured">زنجیرهٔ سفارش و تحویل</p>}
          <h2 id={titleId}>{title}</h2>
          <ol className="workflow-identity__steps" aria-label="خلاصهٔ مسیر فرایند">
            {steps.map((step) => <li key={step}>{step}</li>)}
          </ol>
        </header>
        <div className="workflow-identity__art" aria-hidden="true">
          <div className="workflow-identity__crop">
            <img src={artwork} width="512" height="512" decoding="async" loading={featured ? 'eager' : 'lazy'} alt="" />
          </div>
        </div>
        <div className="workflow-identity__performance">
          <WorkflowSlaRadial kpi={kpi} />
          <FeatheredDivider vertical />
          <dl className="workflow-identity__metrics">
            <div><dt>هدف</dt> <dd>{formatPercentage(kpi.target)}<FeatheredDivider /></dd></div>
            <div><dt className="workflow-identity__sr-only">بازهٔ محاسبه</dt>
              <dd><WindowLabel window={window} /><FeatheredDivider /></dd></div>
            <div><dt className="workflow-identity__sr-only">وضعیت گلوگاه‌ها</dt><dd>{bottleneckLabel}</dd></div>
          </dl>
        </div>
      </div>
      <WorkflowSummary snapshot={snapshot} workflow={workflow} headline={headline} freshness={snapshot.freshness} />
      <button type="button" className="workflow-identity__open" onClick={onInvestigate}
        aria-label={`بررسی مراحل فرایند ${title}`} />
    </article>
  )
}
