import { Skeleton } from 'antd'
import { WorkflowIdentityCard } from './WorkflowIdentityCard'
import { workflowStageIds } from './workflow-control-model'
import type { WorkflowId, WorkflowSnapshot } from './workflow-control-model'

export function WorkflowOverviewLoading() {
  return (
    <div className="workflow-overview__cards" aria-hidden="true">
      {Object.keys(workflowStageIds).map((id) => (
        <div key={id} className="workflow-identity" data-featured={id === 'WF1'}>
          <div className="workflow-identity__layout">
            <div className="workflow-identity__header">
              <Skeleton title={{ width: '70%' }} paragraph={{ rows: 1, width: '90%' }}
                styles={{ title: { marginBlockStart: 0 }, paragraph: { marginBlock: '0.75rem 0' } }} />
            </div>
            <div className="workflow-identity__performance">
              <Skeleton.Avatar size="large" />
              <div className="workflow-identity__divider workflow-identity__divider--vertical" />
              <Skeleton title={false} paragraph={{ rows: 3, width: ['90%', '65%', '74%'] }} />
            </div>
          </div>
          <div className="workflow-identity__summary">
            <Skeleton title={false} paragraph={{ rows: 1, width: '55%' }} styles={{ paragraph: { marginBlock: 0 } }} />
          </div>
        </div>
      ))}
    </div>
  )
}

export function WorkflowOverviewPage({ snapshot, onInvestigate }: {
  snapshot: WorkflowSnapshot
  onInvestigate: (workflowId: WorkflowId) => void
}) {
  return (
    <div className="workflow-overview__cards">
      {snapshot.workflows.map((workflow) => <WorkflowIdentityCard key={workflow.id} snapshot={snapshot} workflow={workflow}
        onInvestigate={() => onInvestigate(workflow.id)} />)}
    </div>
  )
}
