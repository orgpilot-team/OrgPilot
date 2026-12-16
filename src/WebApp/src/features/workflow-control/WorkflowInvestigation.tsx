import { useId } from 'react'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import agreement from './assets/process-identity/agreement.webp'
import logistics from './assets/process-identity/logistics.webp'
import support from './assets/process-identity/support.webp'
import { availabilityLabels, formatPercentage } from './WorkflowSlaRadial'
import { WorkflowStageEvidence } from './WorkflowStageEvidence'
import { WorkflowStageTrack } from './WorkflowStageTrack'
import { severityLabels, workflowCount } from './workflow-investigation-format'
import { selectedStage } from './workflow-investigation-selection'
import type { Workflow, WorkflowId, WorkflowSnapshot, WorkflowStageId } from './workflow-control-model'
import { workflowHeadline } from './workflow-presentation'
import './workflow-investigation.css'

const identities = { WF1: logistics, WF2: support, WF3: agreement } satisfies Record<WorkflowId, string>

function WorkflowSummary({ snapshot, workflow }: { snapshot: WorkflowSnapshot; workflow: Workflow }) {
  const { kpi, window, bottleneckCount } = workflowHeadline(snapshot, workflow)
  const daily = window.kind === 'day'
  const count = bottleneckCount.value
  const partial = workflow.availability === 'partial' || kpi.value.availability === 'partial'
    || bottleneckCount.availability === 'partial'
  const stale = snapshot.freshness === 'stale' || workflow.freshness === 'stale' || kpi.value.freshness === 'stale'
    || bottleneckCount.freshness === 'stale'

  return (
    <section className="workflow-selected" aria-label="وضعیت فرایند منتخب">
      <div>
        <h2>{workflow.label}</h2>
        <p className="workflow-selected__summary">
          <span>پایبندی به SLA: <strong>{kpi.value.value === null
            ? availabilityLabels[kpi.value.availability] : formatPercentage(kpi.value.value)}</strong></span>
          <span>هدف {formatPercentage(kpi.target)}</span>
          <span title={daily ? fullDate(window.endDate) : `${fullDate(window.startDate)} تا ${fullDate(window.endDate)}`}>
            {daily ? fullDate(window.endDate) : fullDate(window.startDate) + ' تا ' + fullDate(window.endDate)}
          </span>
          <span data-severity={kpi.severity}>{severityLabels[kpi.severity]}</span>
        </p>
        <p>{count === null ? `گلوگاه: ${availabilityLabels[bottleneckCount.availability]}`
          : count === 0 && bottleneckCount.availability === 'available' ? 'بدون گلوگاه'
            : `${workflowCount.format(count)} گلوگاه شناسایی‌شده`}
        </p>
        {(partial || stale || (workflow.availability !== 'available' && workflow.availability !== 'partial')) && (
          <p className="workflow-selected__quality">
            {[workflow.availability !== 'available' && availabilityLabels[workflow.availability],
              partial && workflow.availability !== 'partial' && availabilityLabels.partial,
              stale && 'داده به‌روز نیست'].filter(Boolean).join(' · ')}
          </p>
        )}
      </div>
      <img className="workflow-selected__art" src={identities[workflow.id]} alt="" decoding="async" />
    </section>
  )
}

export default function WorkflowInvestigation({ snapshot, workflowId, stageId, onSelectWorkflow, onSelectStage }: {
  snapshot: WorkflowSnapshot | null
  workflowId: WorkflowId
  stageId?: WorkflowStageId
  onSelectWorkflow: (workflowId: WorkflowId) => void
  onSelectStage: (stageId: WorkflowStageId) => void
}) {
  const id = useId()
  const workflow = snapshot?.workflows.find((item) => item.id === workflowId)
  const active = workflow && selectedStage(workflow, stageId)
  if (!workflow || !active || !snapshot) return null

  return (
    <div className="workflow-investigation" data-workflow={workflow.id}>
      <div className="workflow-investigation__workflows" role="group" aria-label="انتخاب فرایند">
        {snapshot.workflows.map((item) => (
          <button key={item.id} type="button" aria-pressed={item.id === workflow.id} onClick={() => onSelectWorkflow(item.id)}>
            {item.label}
          </button>
        ))}
      </div>
      <WorkflowSummary snapshot={snapshot} workflow={workflow} />
      <WorkflowStageTrack key={workflow.id} id={id} snapshot={snapshot} workflow={workflow}
        stageId={active.id} onSelect={onSelectStage} />
      {workflow.stages.map((stage) => (
        <div key={stage.id} role="tabpanel" id={`${id}-panel-${stage.id}`} aria-labelledby={`${id}-tab-${stage.id}`}
          tabIndex={stage.id === active.id ? 0 : undefined} hidden={stage.id !== active.id}>
          {stage.id === active.id && <WorkflowStageEvidence key={snapshot.snapshot.id}
            snapshot={snapshot} workflowId={workflow.id} stage={stage} />}
        </div>
      ))}
    </div>
  )
}
