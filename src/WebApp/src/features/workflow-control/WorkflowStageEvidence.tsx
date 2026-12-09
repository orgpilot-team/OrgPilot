import type { ReactNode } from 'react'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import abandonedLeads from './assets/enterprise-sales/abandoned-leads.webp'
import qualification from './assets/enterprise-sales/qualification.webp'
import delivery from './assets/operational/delivery.webp'
import headset from './assets/operational/headset.webp'
import hourglass from './assets/operational/hourglass.webp'
import checklist from './assets/operational/sla-checklist.webp'
import workload from './assets/operational/workload.webp'
import { WorkflowFeatheredSeparator } from './WorkflowFeatheredSeparator'
import { availabilityLabels, formatPercentage } from './WorkflowSlaRadial'
import { formatHours, severityLabels, workflowCount } from './workflow-investigation-format'
import { metricForDisplay, stageBottleneck, stageMeasure } from './workflow-presentation'
import type { BottleneckAssessment, Measure, WorkflowId, WorkflowSnapshot, WorkflowStage } from './workflow-control-model'

const bottleneckLabels = {
  'no-evidence-in-window': 'گلوگاهی شناسایی نشده است',
  'observed-disruption': 'اختلال مشاهده شده است',
  suspected: 'گلوگاه محتمل است',
  'strongly-supported': 'شواهد از وجود گلوگاه پشتیبانی می‌کند',
  'insufficient-evidence': 'داده برای ارزیابی گلوگاه کافی نیست',
  'not-applicable': 'ارزیابی گلوگاه برای این مرحله کاربرد ندارد',
} satisfies Record<BottleneckAssessment['outcome'], string>

function MeasuredValue({ measure, format = workflowCount.format }: {
  measure: Measure<number>
  format?: (value: number) => string
}) {
  const { value, availability, freshness } = measure
  return (
    <>
      {value === null ? <span className="workflow-evidence__quality">{availabilityLabels[availability]}</span>
        : <><strong>{format(value)}</strong>
          {availability === 'partial' && <small>{availabilityLabels.partial}</small>}</>}
      {freshness === 'stale' && <small>داده به‌روز نیست</small>}
    </>
  )
}

function MetricStatus({ metric }: { metric: ReturnType<typeof metricForDisplay> }) {
  const adverse = metric.severity === 'warning' || metric.severity === 'critical'
  return (
    <span className="workflow-evidence__status" data-severity={metric.severity}>
      {adverse && metric.value.value !== null && <i aria-hidden="true" />}
      {severityLabels[metric.severity]}
    </span>
  )
}

function MetricPanel({ title, description, art, children }: {
  title: string
  description: ReactNode
  art: string
  children: ReactNode
}) {
  return (
    <section className="workflow-evidence">
      <h3>{title}</h3>
      <p className="workflow-evidence__description">{description}</p>
      <div className="workflow-evidence__body">
        {children}
        <img src={art} alt="" decoding="async" className="workflow-evidence__art" />
      </div>
    </section>
  )
}

function MetricLine({ label, children, bar }: { label: string; children: ReactNode; bar?: ReactNode }) {
  return (
    <div className="workflow-evidence__line">
      <dt>{label}</dt><dd>{children}</dd>
      {bar && <dd className="workflow-evidence__graph" aria-hidden="true">{bar}</dd>}
    </div>
  )
}

function asOf(date: string) {
  return <>تا <time dateTime={date}>{fullDate(date)}</time></>
}

function WorkloadPanel({ snapshot, workflowId, stage }: {
  snapshot: WorkflowSnapshot; workflowId: WorkflowId; stage: WorkflowStage
}) {
  const population = workflowId === 'WF1' ? 'سفارش' : workflowId === 'WF2' ? 'تیکت' : 'سرنخ'
  const art = stage.id === 'WF1.4' ? delivery : stage.id === 'WF3.2' ? qualification
    : workflowId === 'WF2' ? headset : workload
  return (
    <MetricPanel title="فشار عملیاتی" description={<>وضعیت کارهای باز {asOf(snapshot.snapshot.observationDate)}</>} art={art}>
      <dl className="workflow-evidence__figures">
        <MetricLine label={`${population} باز`}><MeasuredValue measure={stageMeasure(snapshot, stage, 'open')} /></MetricLine>
        <MetricLine label="دارای دیرکرد"><MeasuredValue measure={stageMeasure(snapshot, stage, 'overdue')} /></MetricLine>
      </dl>
    </MetricPanel>
  )
}

function TimeBar({ value, max }: { value: number; max: number }) {
  return (
    <span className="workflow-evidence__time-bar" aria-hidden="true">
      <span style={{ inlineSize: `${max > 0 ? value / max * 100 : 0}%` }} />
    </span>
  )
}

function TimePanel({ snapshot, stage, optional }: { snapshot: WorkflowSnapshot; stage: WorkflowStage; optional: boolean }) {
  const { deadline } = stage
  const completionDate = snapshot.snapshot.observationDate
  const medianHours = stageMeasure(snapshot, stage, 'elapsed-median')
  const rule = snapshot.definitions[`stage.elapsed-median.${stage.id}`]?.rule
  const medianTargetHours = rule?.kind === 'target-only' ? rule.target : null
  const fixedHours = deadline.kind === 'fixed-hours' ? deadline.hours : null
  const max = Math.max(medianHours.value ?? 0, medianTargetHours ?? 0, fixedHours ?? 0)
  const metricRow = (stage.id === 'WF1.2' || stage.id === 'WF1.3') && stage.rows.find(({ resultId, relation }) =>
    relation === 'direct' && snapshot.definitions[snapshot.results[resultId].metricId].unit === 'hours')
  return (
    <MetricPanel title={optional ? 'زمان پیگیری' : 'عملکرد زمانی'}
      description={optional ? 'از تحویل تا ثبت پیگیری' : <>موارد تکمیل‌شده در <time dateTime={completionDate}>{fullDate(completionDate)}</time></>}
      art={hourglass}>
      <dl className="workflow-evidence__figures" data-timing>
        <MetricLine label="میانهٔ زمان" bar={medianHours.value !== null && <TimeBar value={medianHours.value} max={max} />}>
          <MeasuredValue measure={medianHours} format={formatHours} />
        </MetricLine>
        {medianTargetHours !== null && (
          <MetricLine label="هدف زمانی" bar={<TimeBar value={medianTargetHours} max={max} />}>
            <strong>{formatHours(medianTargetHours)}</strong>
          </MetricLine>
        )}
        {fixedHours !== null && (
          <MetricLine label="مهلت نهایی" bar={<TimeBar value={fixedHours} max={max} />}>
            <strong>{formatHours(fixedHours)}</strong>
          </MetricLine>
        )}
        {deadline.kind === 'order-promise' && <MetricLine label="مهلت نهایی">طبق وعدهٔ همان سفارش</MetricLine>}
        {metricRow && <MetricLine label="وضعیت شاخص زمان">
          <MetricStatus metric={metricForDisplay(snapshot, metricRow.resultId)} />
        </MetricLine>}
      </dl>
    </MetricPanel>
  )
}

function SlaPanel({ snapshot, stage }: { snapshot: WorkflowSnapshot; stage: WorkflowStage }) {
  const orderPromise = stage.deadline.kind === 'order-promise'
  const kpiRow = stage.id === 'WF1.2' && stage.rows.find(({ resultId, relation }) =>
    relation === 'direct' && snapshot.definitions[snapshot.results[resultId].metricId].unit === 'percent')
  const kpi = kpiRow && metricForDisplay(snapshot, kpiRow.resultId)
  return (
    <MetricPanel title={orderPromise ? 'تعهد تحویل' : 'رعایت تعهد زمانی'}
      description={orderPromise ? 'موارد مشمول، بر اساس وعدهٔ تحویل هر سفارش' : 'موارد تکمیل‌شدهٔ مشمول SLA'}
      art={checklist}>
      <dl className="workflow-evidence__figures">
        <MetricLine label="پایبندی به SLA"><MeasuredValue measure={stageMeasure(snapshot, stage, 'sla')}
          format={formatPercentage} /></MetricLine>
        <MetricLine label="در مهلت"><MeasuredValue measure={stageMeasure(snapshot, stage, 'within-sla')} /></MetricLine>
        <MetricLine label="مشمول"><MeasuredValue measure={stageMeasure(snapshot, stage, 'eligible')} /></MetricLine>
        <MetricLine label="تکمیل‌شده"><MeasuredValue measure={stageMeasure(snapshot, stage, 'completed')} /></MetricLine>
        {kpi && kpi.target !== null && <MetricLine label={`هدف ${formatPercentage(kpi.target)}`}>
          <MetricStatus metric={kpi} />
        </MetricLine>}
      </dl>
    </MetricPanel>
  )
}

function FollowUpPanels({ snapshot, stage }: { snapshot: WorkflowSnapshot; stage: WorkflowStage }) {
  return (
    <>
      <MetricPanel title="فعالیت پیگیری" description="پیگیری اختیاری پس از تحویل. SLA برای پیگیری تعریف نشده است." art={headset}>
        <dl className="workflow-evidence__figures">
          <MetricLine label="پیگیری ثبت‌شده"><MeasuredValue measure={stageMeasure(snapshot, stage, 'completed')} /></MetricLine>
        </dl>
      </MetricPanel>
      <TimePanel snapshot={snapshot} stage={stage} optional />
    </>
  )
}

export function WorkflowStageEvidence({ snapshot, workflowId, stage }: {
  snapshot: WorkflowSnapshot; workflowId: WorkflowId; stage: WorkflowStage
}) {
  const { applicability, ownership, participation, freshness, availability } = stage
  const optional = participation === 'optional'
  const abandoned = stageMeasure(snapshot, stage, 'abandoned')
  const hasAbandoned = abandoned.availability !== 'not-applicable'
  const assessment = bottleneckLabels[stageBottleneck(stage)]

  return (
    <>
      {applicability === 'not-applicable' ? (
        <p className="workflow-evidence workflow-evidence--notice">این مرحله برای مشاهدهٔ انتخاب‌شده کاربرد ندارد.</p>
      ) : (
        <div className="workflow-evidence-grid" data-layout={optional ? 'follow-up' : hasAbandoned ? 'abandoned' : 'standard'}>
          {optional ? <FollowUpPanels snapshot={snapshot} stage={stage} /> : (
            <>
              <WorkloadPanel snapshot={snapshot} workflowId={workflowId} stage={stage} />
              <TimePanel snapshot={snapshot} stage={stage} optional={false} />
              <SlaPanel snapshot={snapshot} stage={stage} />
              {hasAbandoned && (
                <MetricPanel title="سرنخ‌های رهاشده" description="خارج از کارهای باز" art={abandonedLeads}>
                  <dl className="workflow-evidence__figures">
                    <MetricLine label="رهاشده"><MeasuredValue measure={abandoned} /></MetricLine>
                  </dl>
                </MetricPanel>
              )}
            </>
          )}
        </div>
      )}
      <footer className="workflow-evidence-footer">
        <WorkflowFeatheredSeparator />
        <span>مسئول مرحله: {ownership.kind === 'assigned' ? (
          <>{ownership.role} · حوزهٔ <bdi>{ownership.scopeId}</bdi></>
        ) : 'مسئول تماس اول هنوز تعیین نشده است'}</span>
        <span>{assessment}</span>
        {applicability === 'unknown' && <span>کاربرد مرحله نامشخص است</span>}
        {availability !== 'available' && <span>{availabilityLabels[availability]}</span>}
        {(freshness === 'stale' || snapshot.freshness === 'stale') && <span>داده به‌روز نیست</span>}
      </footer>
    </>
  )
}
