import type { WorkflowControlAdapter } from './workflow-control-model.ts'
import { isWorkflowRecordRequest, readWorkflowRecordsResponse, readWorkflowResponse } from './workflow-control-validation.ts'

export const workflowMockPath = '/__didrah-dev/workflow-control'
export const workflowMockRecordsSuffix = '/records'
export type WorkflowMockScenario = 'display-states'

async function fetchMock(path: string, signal: AbortSignal) {
  try {
    return await fetch(path, {
      headers: { Accept: 'application/json' },
      credentials: 'same-origin',
      cache: 'no-store',
      redirect: 'manual',
      signal,
    })
  } catch {
    signal.throwIfAborted()
    return null
  }
}

function mockFailure(response: Response | null) {
  if (!response || response.status >= 500 || response.type === 'opaqueredirect') return 'unavailable'
  if (response.status === 401) return 'unauthenticated'
  if (response.status === 403) return 'unauthorized'
  if (response.status === 404) return 'missing'
  if (!response.ok) return 'invalid'
}

export function createWorkflowMockAdapter(scenario?: WorkflowMockScenario): WorkflowControlAdapter {
  return {
    async read({ observationDate, snapshotId }, signal) {
      const query = new URLSearchParams()
      if (observationDate !== undefined) query.set('date', observationDate)
      if (snapshotId !== undefined) query.set('snapshot', snapshotId)
      if (scenario !== undefined) query.set('scenario', scenario)

      const response = await fetchMock(`${workflowMockPath}?${query}`, signal)
      const failure = mockFailure(response)
      if (!response || failure) return { kind: failure ?? 'unavailable' }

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
    async readRecords(request, signal) {
      signal.throwIfAborted()
      if (!isWorkflowRecordRequest(request)) return { kind: 'invalid' }
      if (scenario !== undefined) return { kind: 'unavailable' }
      const query = new URLSearchParams({ request: JSON.stringify(request) })
      const response = await fetchMock(`${workflowMockPath}${workflowMockRecordsSuffix}?${query}`, signal)
      if (response?.status === 409) return { kind: 'conflict' }
      const failure = mockFailure(response)
      if (!response || failure) return { kind: failure ?? 'unavailable' }
      try {
        const page = readWorkflowRecordsResponse(await response.json(), request)
        signal.throwIfAborted()
        return page ?? { kind: 'invalid' }
      } catch (error) {
        signal.throwIfAborted()
        return { kind: error instanceof SyntaxError ? 'invalid' : 'unavailable' }
      }
    },
  }
}
