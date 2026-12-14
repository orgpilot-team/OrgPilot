import { useCallback, useLayoutEffect, useState } from 'react'
import type { fetchScopedDashboardRoot } from './analytics/scoped-dashboard-api'
import type { ScopedDashboardRootResult } from './analytics/scoped-dashboard-model'

type DateSelection = { date?: string }
type AccessLost = 'unauthenticated' | 'forbidden'

type ScopedDashboardRead = {
  selection: DateSelection | null
  scope: { name: string; dates: readonly string[] } | null
  result: ScopedDashboardRootResult | { kind: 'loading' }
}

export function clearScopedDashboardRead(kind: AccessLost | 'unavailable'): ScopedDashboardRead {
  return { selection: null, scope: null, result: { kind } }
}

export function startScopedDashboardRead(scope: ScopedDashboardRead['scope'], date?: string): ScopedDashboardRead {
  return { selection: { date }, scope, result: { kind: 'loading' } }
}

export function suspendScopedDashboardRead(read: ScopedDashboardRead): ScopedDashboardRead {
  return read.selection ? startScopedDashboardRead(read.scope, read.selection.date) : read
}

export function finishScopedDashboardRead(current: ScopedDashboardRead, selection: DateSelection,
  result: ScopedDashboardRootResult): ScopedDashboardRead {
  if (current.selection !== selection) return current
  if (result.kind === 'unauthenticated' || result.kind === 'forbidden') return clearScopedDashboardRead(result.kind)
  const scope = result.kind === 'available' ? { name: result.scope.name, dates: result.referenceDates } : current.scope
  return { selection, scope, result }
}

export type ScopedDashboardRootOptions = {
  scopeId: string | null
  authorizationKey: string | null
  beforeArrival: boolean
  readRoot: typeof fetchScopedDashboardRoot | undefined
}

export function useScopedDashboardRoot({ scopeId, authorizationKey, beforeArrival, readRoot }: ScopedDashboardRootOptions,
  readSuspended: boolean) {
  const canRead = Boolean(scopeId && authorizationKey && readRoot)
  const [read, setRead] = useState(() => canRead ? startScopedDashboardRead(null) : clearScopedDashboardRead('unavailable'))
  const { selection, scope, result } = read

  useLayoutEffect(() => {
    if (readSuspended) setRead(suspendScopedDashboardRead)
  }, [readSuspended])

  useLayoutEffect(() => {
    if (readSuspended || !scopeId || !authorizationKey || !selection || !readRoot) return

    const request = new AbortController()
    const finish = (nextResult: ScopedDashboardRootResult) => {
      if (!request.signal.aborted) setRead((current) => finishScopedDashboardRead(current, selection, nextResult))
    }
    void readRoot(request.signal, { scopeId, authorizationKey, beforeArrival, date: selection.date }).then(finish,
      () => finish({ kind: 'error' }))
    return () => request.abort()
  }, [readSuspended, scopeId, authorizationKey, beforeArrival, selection, readRoot])

  const onAccessLost = useCallback((kind: AccessLost) => {
    setRead(clearScopedDashboardRead(kind))
  }, [])

  const root = result.kind === 'available' ? result : undefined
  const date = root?.snapshot.referenceDate ?? selection?.date

  function refresh() {
    setRead((current) => current.selection ? startScopedDashboardRead(current.scope, date) : current)
  }

  function selectDate(nextDate: string) {
    if (nextDate === date && (result.kind === 'available' || result.kind === 'loading')) return
    setRead((current) => current.selection && current.scope?.dates.includes(nextDate)
      ? startScopedDashboardRead(current.scope, nextDate) : current)
  }

  return { root, date, scope, kind: result.kind, selectDate, refresh, canRead, onAccessLost }
}
