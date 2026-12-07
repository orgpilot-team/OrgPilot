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
import type { EvaluatedKpi, Measure, WorkflowId, WorkflowStage } from './workflow-control-model'

const bottleneckReasons = {
  slowdown: 'میانهٔ زمان بیشتر از هدف است',
  'overdue-backlog': 'کار بازِ دارای دیرکرد وجود دارد',
  both: 'میانهٔ زمان بیشتر از هدف است و کار بازِ دارای دیرکرد وجود دارد',
}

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

function MetricStatus({ metric }: { metric: EvaluatedKpi }) {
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

function WorkloadPanel({ workflowId, stage }: { workflowId: WorkflowId; stage: WorkflowStage }) {
  const population = workflowId === 'WF1' ? 'سفارش' : workflowId === 'WF2' ? 'تیکت' : 'سرنخ'
  const art = stage.id === 'WF1.4' ? delivery : stage.id === 'WF3.2' ? qualification
    : workflowId === 'WF2' ? headset : workload
  return (
    <MetricPanel title="فشار عملیاتی" description={<>وضعیت کارهای باز {asOf(stage.backlogAsOfDate)}</>} art={art}>
      <dl className="workflow-evidence__figures">
        <MetricLine label={`${population} باز`}><MeasuredValue measure={stage.open} /></MetricLine>
        <MetricLine label="دارای دیرکرد"><MeasuredValue measure={stage.overdue} /></MetricLine>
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

function TimePanel({ stage, optional }: { stage: WorkflowStage; optional: boolean }) {
  const { medianHours, medianTargetHours, deadline, completionDate } = stage
  const fixedHours = deadline.kind === 'fixed-hours' ? deadline.hours : null
  const max = Math.max(medianHours.value ?? 0, medianTargetHours ?? 0, fixedHours ?? 0)
  const metrics = stage.relatedMetrics.filter(({ unit }) => unit === 'hours')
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
        {metrics.map((metric) => (
          <MetricLine key={metric.id} label="وضعیت شاخص زمان"><MetricStatus metric={metric} /></MetricLine>
        ))}
      </dl>
    </MetricPanel>
  )
}

function SlaPanel({ stage }: { stage: WorkflowStage }) {
  const { sla, completed, deadline, relatedMetrics } = stage
  const orderPromise = deadline.kind === 'order-promise'
  const metrics = relatedMetrics.filter(({ unit }) => unit === 'percent')
  return (
    <MetricPanel title={orderPromise ? 'تعهد تحویل' : 'رعایت تعهد زمانی'}
      description={orderPromise ? 'موارد مشمول، بر اساس وعدهٔ تحویل هر سفارش' : 'موارد تکمیل‌شدهٔ مشمول SLA'}
      art={checklist}>
      <dl className="workflow-evidence__figures">
        <MetricLine label="پایبندی به SLA"><MeasuredValue measure={sla.percentage} format={formatPercentage} /></MetricLine>
        <MetricLine label="در مهلت"><MeasuredValue measure={sla.withinSla} /></MetricLine>
        <MetricLine label="مشمول"><MeasuredValue measure={sla.eligible} /></MetricLine>
        <MetricLine label="تکمیل‌شده"><MeasuredValue measure={completed} /></MetricLine>
        {metrics.map((metric) => (
          <MetricLine key={metric.id} label={`هدف ${formatPercentage(metric.target)}`}><MetricStatus metric={metric} /></MetricLine>
        ))}
      </dl>
    </MetricPanel>
  )
}

function FollowUpPanels({ stage }: { stage: WorkflowStage }) {
  return (
    <>
      <MetricPanel title="فعالیت پیگیری" description="پیگیری اختیاری پس از تحویل. SLA برای پیگیری تعریف نشده است." art={headset}>
        <dl className="workflow-evidence__figures">
          <MetricLine label="پیگیری ثبت‌شده"><MeasuredValue measure={stage.completed} /></MetricLine>
        </dl>
      </MetricPanel>
      <TimePanel stage={stage} optional />
    </>
  )
}

export function WorkflowStageEvidence({ workflowId, stage }: { workflowId: WorkflowId; stage: WorkflowStage }) {
  const { applicability, ownership, participation, bottleneck, freshness, availability } = stage
  const optional = participation === 'optional'
  const hasAbandoned = stage.abandoned.availability !== 'not-applicable'
  const detected = bottleneck.kind === 'detected'
  const assessment = detected ? bottleneckReasons[bottleneck.reason] : bottleneck.kind === 'clear'
    ? 'گلوگاهی شناسایی نشده است'
    : bottleneck.reason === 'no-registered-assessment' ? 'ارزیابی گلوگاه برای این مرحله تعریف نشده است'
      : 'داده برای ارزیابی گلوگاه کافی نیست'

  return (
    <>
      {applicability === 'not-applicable' ? (
        <p className="workflow-evidence workflow-evidence--notice">این مرحله برای مشاهدهٔ انتخاب‌شده کاربرد ندارد.</p>
      ) : (
        <div className="workflow-evidence-grid" data-layout={optional ? 'follow-up' : hasAbandoned ? 'abandoned' : 'standard'}>
          {optional ? <FollowUpPanels stage={stage} /> : (
            <>
              <WorkloadPanel workflowId={workflowId} stage={stage} />
              <TimePanel stage={stage} optional={false} />
              <SlaPanel stage={stage} />
              {hasAbandoned && (
                <MetricPanel title="سرنخ‌های رهاشده" description="خارج از کارهای باز" art={abandonedLeads}>
                  <dl className="workflow-evidence__figures">
                    <MetricLine label="رهاشده"><MeasuredValue measure={stage.abandoned} /></MetricLine>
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
          <><bdi>{ownership.managerId}</bdi> · حوزهٔ <bdi>{ownership.scopeId}</bdi></>
        ) : 'مسئول تماس اول هنوز تعیین نشده است'}</span>
        <span>{detected ? `گلوگاه: ${assessment}` : assessment}</span>
        {applicability === 'unknown' && <span>کاربرد مرحله نامشخص است</span>}
        {availability !== 'available' && <span>{availabilityLabels[availability]}</span>}
        {freshness === 'stale' && <span>داده به‌روز نیست</span>}
      </footer>
    </>
  )
}
