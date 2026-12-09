import { motion, useReducedMotion } from 'motion/react'
import { useRef } from 'react'
import type { KeyboardEvent } from 'react'
import firstContact from './assets/enterprise-sales/first-contact.webp'
import qualification from './assets/enterprise-sales/qualification.webp'
import proposal from './assets/enterprise-sales/proposal.webp'
import contract from './assets/operational/contract.webp'
import delivery from './assets/operational/delivery.webp'
import headset from './assets/operational/headset.webp'
import inspection from './assets/operational/inspection.webp'
import payment from './assets/operational/payment.webp'
import shipping from './assets/operational/shipping.webp'
import checklist from './assets/operational/sla-checklist.webp'
import picking from './assets/process-identity/warehouse-picking.webp'
import { WorkflowFeatheredSeparator } from './WorkflowFeatheredSeparator'
import { availabilityLabels, formatPercentage } from './WorkflowSlaRadial'
import { bottleneckLabels, workflowCount } from './workflow-investigation-format'
import { stageTabIndex } from './workflow-investigation-selection'
import { stageBottleneck, stageSla } from './workflow-presentation'
import type { Workflow, WorkflowSnapshot, WorkflowStage, WorkflowStageId } from './workflow-control-model'

const artwork = {
  'WF1.1': payment,
  'WF1.2': picking,
  'WF1.3': shipping,
  'WF1.4': delivery,
  'WF1.5': headset,
  'WF2.1': headset,
  'WF2.2': inspection,
  'WF2.3': checklist,
  'WF3.1': firstContact,
  'WF3.2': qualification,
  'WF3.3': proposal,
  'WF3.4': contract,
} satisfies Record<WorkflowStageId, string>

const selectionTransition = { duration: .24, ease: [.22, 1, .36, 1] as const }

function StageStatus({ snapshot, stage }: { snapshot: WorkflowSnapshot; stage: WorkflowStage }) {
  const { availability, applicability, freshness, participation, deadline } = stage
  const sla = stageSla(snapshot, stage)
  const outcome = stageBottleneck(stage)
  const stale = snapshot.freshness === 'stale' || freshness === 'stale' || sla?.freshness === 'stale'
  return (
    <>
      <span className="workflow-stage__sla">
        {deadline.kind === 'none' ? (
          participation === 'optional' ? 'اختیاری · بدون SLA' : 'بدون SLA'
        ) : (
          <>SLA: {sla?.value == null ? availabilityLabels[sla?.availability ?? 'missing']
            : <bdi>{formatPercentage(sla.value)}</bdi>}</>
        )}
      </span>
      <span className="workflow-stage__notes">
        <span className="workflow-stage__bottleneck" data-bottleneck={outcome}>
          {(outcome === 'unknown' || outcome === 'not-applicable') && 'گلوگاه: '}{bottleneckLabels[outcome]}
        </span>
        {participation === 'bypassable' && <span>در مسیر بازرسی</span>}
        {applicability === 'not-applicable' && <span>مرحله کاربرد ندارد</span>}
        {applicability === 'unknown' && <span>کاربرد نامشخص</span>}
        {availability !== 'available' && availability !== sla?.availability && <span>{availabilityLabels[availability]}</span>}
        {sla?.availability === 'partial' && sla.value !== null && <span>پوشش SLA ناقص است</span>}
        {stale && <span>داده به‌روز نیست</span>}
      </span>
    </>
  )
}

export function WorkflowStageTrack({ id, snapshot, workflow, stageId, onSelect }: {
  id: string
  snapshot: WorkflowSnapshot
  workflow: Workflow
  stageId: WorkflowStageId
  onSelect: (stageId: WorkflowStageId) => void
}) {
  const tabs = useRef<Partial<Record<WorkflowStageId, HTMLButtonElement | null>>>({})
  const reducedMotion = useReducedMotion()
  const { stages, bottleneckSummary: { count: bottleneckCount } } = workflow
  const hasBypass = stages.some(({ participation }) => participation === 'bypassable')

  function handleKeyDown(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    const target = stageTabIndex(event.key, index, stages.length)
    if (target === null) return
    event.preventDefault()
    const next = stages[target].id
    onSelect(next)
    tabs.current[next]?.focus()
  }

  return (
    <section className="workflow-stage-track" aria-labelledby={`${id}-track`}>
      <header>
        <h2 id={`${id}-track`}>مراحل فرایند</h2>
        <span>{workflowCount.format(stages.length)} مرحله · {bottleneckCount.value === null
          ? availabilityLabels[bottleneckCount.availability]
          : `${workflowCount.format(bottleneckCount.value)} گلوگاه`}</span>
      </header>
      <WorkflowFeatheredSeparator />
      <div className="workflow-stage-track__tabs" role="tablist" aria-labelledby={`${id}-track`} dir="rtl">
        {stages.map((stage, index) => {
          const selected = stage.id === stageId
          const next = stages[index + 1]
          return (
            <motion.div key={stage.id} role="presentation" className="workflow-stage"
              data-selected={selected} layout={reducedMotion ? false : true} transition={selectionTransition}>
              <button type="button" role="tab" tabIndex={selected ? 0 : -1}
                ref={(element) => { tabs.current[stage.id] = element }}
                id={`${id}-tab-${stage.id}`} aria-selected={selected} aria-controls={`${id}-panel-${stage.id}`}
                className="workflow-stage__button"
                data-severity={stage.applicability === 'not-applicable' ? undefined : stage.health.severity}
                onClick={() => onSelect(stage.id)} onKeyDown={(event) => handleKeyDown(event, index)}>
                <motion.img src={artwork[stage.id]} alt="" decoding="async" className="workflow-stage__art"
                  layout={!reducedMotion} transition={selectionTransition} />
                <span className="workflow-stage__heading">{stage.label}</span>
                <WorkflowFeatheredSeparator />
                <StageStatus snapshot={snapshot} stage={stage} />
              </button>
              {next && <svg className="workflow-stage__arrow" viewBox="0 0 20 12"
                data-optional={next.participation === 'optional'} aria-hidden="true" focusable="false">
                <path d="M18 6H4" />
                <path d="m8 2-4 4 4 4" />
              </svg>}
            </motion.div>
          )
        })}
      </div>
      {hasBypass && (
        <div className="workflow-stage-track__bypass">
          <svg viewBox="0 0 100 12" aria-hidden="true" focusable="false">
            <path d="M98 2v4H3m4-4L3 6l4 4" />
          </svg>
          <span>مسیر جایگزین: حل مستقیم پس از پاسخ اول، بدون بازرسی انبار</span>
        </div>
      )}
    </section>
  )
}
