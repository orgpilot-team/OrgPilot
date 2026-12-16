import { useEffect, useState } from 'react'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { fetchAccountSession } from '../../shared/session/account-session'

export type Entry = {
  assignmentId?: string; startedAt?: string; jobId: string; conversationId: string; acceptance: string; ownerId: string
  proposedDue: string; decisionDay: string; registeredAt: string | null; confirmedAt: string | null; reviewedAt: string | null
}
export type Stage = 'reviewing' | 'reviewed' | 'executed'
export const stages = { reviewing: 'در حال بررسی', reviewed: 'بررسی تکمیل شد', executed: 'اجرای اقدام گزارش شد' }
export type Progress = { stage: Stage; report: string; day: string; recordedAt: string }
export type Point = { date: string; value: string; met: boolean }
export type Decision = {
  previewScene?: string
  progress?: Progress[]
  outcome?: { start: string; end: string; cutoff: string; points: Point[]; misses: number; originalMisses: number
    result: 'pending' | 'improved' | 'worse' | 'unchanged' }
  entry: Entry; action: string; criterion: string; risk: string
  metric: { measure: string; receipt: string; target: string; label: string
    days: { date: string; value: string; met: boolean }[] }
}
type Command = Pick<Entry, 'jobId' | 'conversationId'> & { acceptance: string; confirmed: boolean; previewScene?: string }
const changed = 'didrah-weekly-decision-change'

export function useWeeklyDecisions() {
  const { accountSession, dashboardAccessKey, readSuspended } = usePresentationContext()
  const manager = accountSession?.managerId
  const snapshot = accountSession?.dashboard?.snapshotId
  const key = !readSuspended && accountSession?.dashboard?.scopeId === 'ORG' ? dashboardAccessKey : null
  const [state, setState] = useState<{ key: string; items: Decision[]; error?: boolean }>()
  const [revision, setRevision] = useState(0)

  async function request(signal: AbortSignal, command?: Command) {
    if (!key || !manager || !snapshot) throw Error()
    const headers: Record<string, string> = { Accept: 'application/json' }
    if (command) {
      const current = await fetchAccountSession(signal)
      if (current.kind !== 'authenticated' || current.session.managerId !== manager ||
          current.session.dashboard?.snapshotId !== snapshot) throw Error()
      headers['X-OrgPilot-Antiforgery'] = current.session.antiforgeryToken
      headers['Content-Type'] = 'application/json'
    }
    const response = await fetch('/api/account/questions/weekly-decisions' +
      (command && !command.confirmed ? '/preview' : ''), {
      signal: AbortSignal.any([signal, AbortSignal.timeout(30000)]), headers, cache: 'no-store',
      credentials: 'same-origin', redirect: 'error', method: command ? 'POST' : 'GET',
      body: command && JSON.stringify({ ...command, assignSupport: command.confirmed, snapshotId: snapshot }),
    })
    if (!command && response.status === 404) return
    if (!response.ok) throw Error()
    const data = await response.json()
    signal.throwIfAborted()
    if (data.managerId !== manager || data.snapshotId !== snapshot || !Array.isArray(data.decisions) ||
        !data.decisions.every((d: Decision) => d.entry.jobId && d.metric.days.length === 7 &&
          d.metric.measure === 'K_ORG_FRT_MED' && d.action && d.criterion) ||
        (command && !data.decisions.some((d: Decision) => d.entry.jobId === command.jobId &&
          d.entry.conversationId === command.conversationId && (command.confirmed ? d.entry.confirmedAt : !d.entry.registeredAt)))) throw Error()
    if (command && !command.confirmed) return data.decisions[0] as Decision
    setState({ key, items: data.decisions })
    if (command) window.dispatchEvent(new Event(changed))
  }

  useEffect(() => {
    if (!key) { setState(undefined); return }
    const controller = new AbortController()
    const refresh = () => setRevision(n => n + 1)
    window.addEventListener('focus', refresh)
    window.addEventListener(changed, refresh)
    void request(controller.signal).catch(() => {
      if (!controller.signal.aborted) setState({ key, items: [], error: true })
    })
    return () => { controller.abort(); window.removeEventListener('focus', refresh); window.removeEventListener(changed, refresh) }
  }, [key, revision])

  return { items: state?.key === key ? state?.items ?? [] : [], manager,
    error: state?.key === key && state?.error, request, retry: () => setRevision(n => n + 1) }
}
