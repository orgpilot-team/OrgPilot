import { validateComponent } from '../../shared/api/contract-validation.ts'
import type { WorkflowStateResponse } from '../../shared/api/account-contract.ts'
import { dashboardAccessKey, fetchAccountSession } from '../../shared/session/account-session.ts'
import type { WorkflowControlAdapter, WorkflowReadResult } from './workflow-control-model.ts'
import { isObservationDate, readWorkflowResponse } from './workflow-control-validation.ts'

/** Product transport. No client-side cohort, severity or bottleneck reconstruction. */
export function createWorkflowBackendAdapter(expectedAccessKey: string): WorkflowControlAdapter {
  return {
    async read({ observationDate, snapshotId }, signal): Promise<WorkflowReadResult> {
      if ((observationDate === undefined) !== (snapshotId === undefined) ||
        (observationDate !== undefined && !isObservationDate(observationDate)) ||
        (snapshotId !== undefined && (!snapshotId || snapshotId.length > 128))) return { kind: 'invalid' }
      const account = await fetchAccountSession(signal)
      if (account.kind === 'unauthenticated') return { kind: 'unauthenticated' }
      if (account.kind === 'forbidden') return { kind: 'unauthorized' }
      if (account.kind !== 'authenticated') return { kind: account.kind }
      const session = account.session
      const dashboard = session.dashboard
      if (!dashboard || dashboard.managedScopeType !== 'organization' ||
        !session.capabilities.includes('workflow-control') ||
        dashboardAccessKey(session) !== expectedAccessKey) return { kind: 'unauthorized' }
      const query = new URLSearchParams({ scopeId: dashboard.scopeId, expectedSnapshotId: dashboard.snapshotId })
      if (observationDate !== undefined && snapshotId !== undefined) {
        query.set('dataThrough', observationDate)
        query.set('expectedHistoricalSnapshotId', snapshotId)
      }
      try {
        const response = await fetch('/api/account/dashboard/workflows?' + query, {
          headers: { Accept: 'application/json' }, credentials: 'same-origin', cache: 'no-store', redirect: 'manual',
          signal: AbortSignal.any([signal, AbortSignal.timeout(30_000)]),
        })
        if (response.status === 401) return { kind: 'unauthenticated' }
        if (response.status === 403) return { kind: 'unauthorized' }
        if (response.status === 409 || response.status === 404) return { kind: 'missing' }
        if (!response.ok) return { kind: 'unavailable' }
        const raw: unknown = await response.json()
        signal.throwIfAborted()
        if (!validateComponent('WorkflowStateResponse', raw)) return { kind: 'invalid' }
        const envelope = raw as WorkflowStateResponse
        if (envelope.scopeId !== dashboard.scopeId || envelope.snapshot.id !== (snapshotId ?? dashboard.snapshotId) ||
          (observationDate === undefined && (envelope.snapshot.policyVersion !== dashboard.policyVersion ||
            envelope.snapshot.organizationVersion !== dashboard.organizationVersion)) ||
          (observationDate !== undefined && envelope.cutoff !== observationDate)) return { kind: 'invalid' }
        if (envelope.controlRoom == null) return { kind: 'missing' }
        const read = readWorkflowResponse(envelope.controlRoom)
        if (!read || read.selection.provenance.kind !== 'backend' ||
          read.selection.organizationScopeId !== dashboard.scopeId ||
          read.selection.snapshot.id !== envelope.snapshot.id ||
          read.selection.snapshot.observationDate !== envelope.cutoff ||
          read.selection.versions.organization !== envelope.snapshot.organizationVersion) return { kind: 'invalid' }
        // The workflow endpoint intersects current and pinned organization-wide aggregate
        // authority on the server. Dashboard.visibleScopes describes ordinary metric reads,
        // not this dedicated aggregate resource; using it here would reject valid team stages.
        signal.throwIfAborted()
        return { kind: 'available', read }
      } catch (error) {
        signal.throwIfAborted()
        return { kind: error instanceof SyntaxError ? 'invalid' : 'unavailable' }
      }
    },
    // The final Control Room MVP is aggregate-only.
    async readRecords() {
      return { kind: 'unavailable' }
    },
  }
}
