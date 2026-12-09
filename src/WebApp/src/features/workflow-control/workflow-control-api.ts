import type { WorkflowControlAdapter } from './workflow-control-model.ts'
import { readWorkflowResponse } from './workflow-control-validation.ts'

export const workflowMockPath = '/__didrah-dev/workflow-control'
export type WorkflowMockScenario = 'display-states'

export function createWorkflowMockAdapter(scenario?: WorkflowMockScenario): Pick<WorkflowControlAdapter, 'read'> {
  return {
    async read({ observationDate, snapshotId }, signal) {
      const query = new URLSearchParams()
      if (observationDate !== undefined) query.set('date', observationDate)
      if (snapshotId !== undefined) query.set('snapshot', snapshotId)
      if (scenario !== undefined) query.set('scenario', scenario)

      let response: Response
      try {
        response = await fetch(`${workflowMockPath}?${query}`, {
          headers: { Accept: 'application/json' },
          credentials: 'same-origin',
          cache: 'no-store',
          redirect: 'manual',
          signal,
        })
      } catch {
        signal.throwIfAborted()
        return { kind: 'unavailable' }
      }
      if (response.status === 401) return { kind: 'unauthenticated' }
      if (response.status === 403) return { kind: 'unauthorized' }
      if (response.status === 404) return { kind: 'missing' }
      if (response.status >= 500 || response.type === 'opaqueredirect') return { kind: 'unavailable' }
      if (!response.ok) return { kind: 'invalid' }

      try {
        const read = readWorkflowResponse(await response.json())
        if (!read || read.selection.organizationScopeId !== 'ORG') return { kind: 'invalid' }
        const { snapshot, provenance } = read.selection
        if ((observationDate !== undefined && observationDate !== snapshot.observationDate) ||
          (snapshotId !== undefined && snapshotId !== snapshot.id) ||
          (scenario !== undefined ? provenance.kind !== 'synthetic' || provenance.scenario !== scenario :
            provenance.kind !== 'dataset')) return { kind: 'invalid' }
        return { kind: 'available', read }
      } catch (error) {
        signal.throwIfAborted()
        return { kind: error instanceof SyntaxError ? 'invalid' : 'unavailable' }
      }
    },
  }
}
