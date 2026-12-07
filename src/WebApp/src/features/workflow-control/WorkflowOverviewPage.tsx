import { WorkflowIdentityCard } from './WorkflowIdentityCard'
import type { Workflow, WorkflowId } from './workflow-control-model'

export function WorkflowOverviewPage({ workflows, onInvestigate }: {
  workflows: readonly Workflow[]
  onInvestigate: (workflowId: WorkflowId) => void
}) {
  return (
    <div className="workflow-overview__cards">
      {workflows.map((workflow) => <WorkflowIdentityCard key={workflow.id} workflow={workflow}
        onInvestigate={() => onInvestigate(workflow.id)} />)}
    </div>
  )
}
