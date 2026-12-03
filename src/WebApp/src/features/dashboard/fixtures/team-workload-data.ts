import type { AccountSession } from '../../../shared/session/account-session'
import { sameSnapshot } from '../analytics/dashboard-api-validation.ts'
import type { AnalyticalSnapshot } from '../analytics/dashboard-analytics-model'
import type { TeamWorkload, TeamWorkloadRow } from '../analytics/scoped-dashboard-model'
import reference from './team-workload-reference-data.json' with { type: 'json' }

type WorkloadSnapshot = AnalyticalSnapshot & {
  workloads: Readonly<Partial<Record<string, readonly TeamWorkloadRow[] | null>>>
}

const supervisors = new Map(Object.entries(reference.supervisors))
const snapshots = new Map<string, WorkloadSnapshot>(reference.snapshots.map((snapshot) => [snapshot.snapshotId, snapshot]))

export function readTeamWorkloadFixture({ managerId, dashboard }: AccountSession,
  snapshot: AnalyticalSnapshot): TeamWorkload | undefined {
  if (dashboard?.role !== 'teamSupervisor' || dashboard.managedScopeType !== 'team' ||
    dashboard.policyVersion !== 'manager-read-projections-v1' || supervisors.get(dashboard.scopeId) !== managerId) {
    return undefined
  }
  const selected = snapshots.get(snapshot.snapshotId)
  if (!reference.organizationVersions.includes(dashboard.organizationVersion) || !selected || !sameSnapshot(selected, snapshot)) {
    return { kind: 'unavailable' }
  }

  const rows = selected.workloads[dashboard.scopeId]
  return rows == null ? { kind: 'unavailable' } : { kind: 'available', rows }
}
