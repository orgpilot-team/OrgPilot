import type { AccountSession } from '../../shared/session/account-session.ts'
import type { QuestionHistoryItem } from '../../shared/api/account-contract.ts'

type Dashboard = NonNullable<AccountSession['dashboard']>
type Requested = { conversation: string | null; scope: string | null; snapshot: string | null }

/** An existing conversation retains its latest persisted scope and snapshot.
 * History is contextual, not a new authorization grant. The backend resolves
 * the historical revision and rechecks both current and pinned authority. */
export function questionContext(dashboard: Dashboard, entry: QuestionHistoryItem | undefined, requested: Requested) {
  if (requested.conversation && (!entry || entry.conversationId !== requested.conversation)) return null
  if (entry && (requested.scope !== null && requested.scope !== entry.scopeId ||
      requested.snapshot !== null && requested.snapshot !== entry.snapshotId)) return null
  const scopeId = entry?.scopeId ?? requested.scope ?? dashboard.scopeId
  const snapshotId = entry?.snapshotId ?? requested.snapshot ?? dashboard.snapshotId
  if (!snapshotId.trim() || snapshotId.length > 200 ||
      !dashboard.visibleScopes.some(scope => scope.id === scopeId)) return null
  return { scopeId, snapshotId }
}
