import { WorkflowIdentityCard } from './WorkflowIdentityCard'
import type { WorkflowId, WorkflowSnapshot } from './workflow-control-model'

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
