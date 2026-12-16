import { DownOutlined } from '@ant-design/icons'
import { useId, useState } from 'react'
import { WorkflowAnalyticalRows } from './WorkflowAnalyticalRows'
import { WorkflowFeatheredSeparator } from './WorkflowFeatheredSeparator'
import { availabilityLabels } from './WorkflowSlaRadial'
import type { WorkflowId, WorkflowSnapshot, WorkflowStage } from './workflow-control-model'
import { bottleneckLabels } from './workflow-investigation-format'
import { stageBottleneck } from './workflow-presentation'

export function WorkflowStageEvidence({ snapshot, workflowId, stage }: {
  snapshot: WorkflowSnapshot; workflowId: WorkflowId; stage: WorkflowStage
}) {
  const [expanded, setExpanded] = useState(false)
  const id = useId()
  const scopes: Record<string, string> = { T_CMP: 'تیم شکایات', T_RSP: 'تیم پاسخ‌گویی', T_SHP: 'تیم ارسال',
    T_WH: 'تیم انبار', T_ENT: 'فروش سازمانی', T_DIG: 'فروش دیجیتال', U_SUP: 'واحد پشتیبانی' }
  const { applicability, ownership, freshness, availability } = stage

  return (
    <div className="workflow-analysis">
      <section className="workflow-analysis__section" aria-labelledby={`${id}-primary`}>
        <h3 id={`${id}-primary`}>شاخص‌های مرحلهٔ {stage.label}</h3>
        {stage.id === 'WF2.1' && <p className="workflow-analysis__notice">
          این مرحله فقط پاسخ اول به شکایت‌ها را می‌سنجد. شاخص پاسخ اول سازمان بر پایهٔ میانهٔ زمان پاسخ در خط اول پشتیبانی است.
        </p>}
        {applicability === 'not-applicable' && (
          <p className="workflow-analysis__notice">این مرحله برای مشاهدهٔ انتخاب‌شده کاربرد ندارد.</p>
        )}
        <WorkflowAnalyticalRows snapshot={snapshot} workflowId={workflowId} stage={stage} section="primary" />
      </section>
      <section className="workflow-analysis__section" aria-labelledby={`${id}-supplementary`}>
        <h3>
          <button type="button" className="workflow-analysis__toggle" id={`${id}-supplementary`}
            aria-expanded={expanded} aria-controls={`${id}-content`} onClick={() => setExpanded(!expanded)}>
            اطلاعات تکمیلی مرحله
            <DownOutlined aria-hidden="true" />
          </button>
        </h3>
        <div id={`${id}-content`} hidden={!expanded}>
          {expanded && <WorkflowAnalyticalRows snapshot={snapshot} workflowId={workflowId} stage={stage} section="supplementary" />}
        </div>
      </section>
      <footer className="workflow-evidence-footer">
        <WorkflowFeatheredSeparator />
        <span>مسئول مرحله: {ownership.kind === 'assigned' ? (
          <>{ownership.role} · <bdi>{scopes[ownership.scopeId] ?? ownership.scopeId}</bdi></>
        ) : 'مسئول تماس اول هنوز تعیین نشده است'}</span>
        <span>ارزیابی گلوگاه: {bottleneckLabels[stageBottleneck(stage)]}</span>
        {applicability === 'unknown' && <span>کاربرد مرحله نامشخص است</span>}
        {availability !== 'available' && <span>{availabilityLabels[availability]}</span>}
        {(freshness === 'stale' || snapshot.freshness === 'stale') && <span>داده به‌روز نیست</span>}
      </footer>
    </div>
  )
}
