import { useCallback, useLayoutEffect, useState } from 'react'
import { usePresentationContext, usePresentationReadScope } from '../../../shared/session/PresentationContext'
import { createPresentationReadCache } from '../../../shared/session/presentation-read-cache'
import type { ScopedDashboardReader } from '../analytics/scoped-dashboard-api'
import { SeniorDashboard } from './SeniorDashboard'
import type { fetchSeniorDashboardMock } from './senior-dashboard-api'
import type { SeniorDashboardResult } from './senior-dashboard-model'

type DashboardRead = {
  selection: { date?: string }
  dates: readonly string[]
  result: SeniorDashboardResult
  isReading: boolean
}

const dashboardReads = createPresentationReadCache<Extract<SeniorDashboardResult, { kind: 'available' }>>()

export function OrganizationDashboard({ authorizationKey, beforeArrival, readRoot, readScope }: {
  authorizationKey: string | null
  beforeArrival: boolean
  readRoot: typeof fetchSeniorDashboardMock | undefined
  readScope: ScopedDashboardReader | undefined
}) {
  const { readSuspended } = usePresentationContext()
  const cacheScope = usePresentationReadScope()
  const cacheKey = beforeArrival ? 'before-arrival' : 'current'
  const canRead = Boolean(readRoot && authorizationKey)
  const [read, setRead] = useState<DashboardRead>(() => {
    const cached = canRead ? dashboardReads.get(cacheScope, cacheKey) : undefined
    return {
      selection: {}, dates: cached?.referenceDates ?? [],
      result: cached ?? { kind: canRead ? 'loading' : 'unavailable' }, isReading: canRead,
    }
  })
  const { selection, dates, result, isReading } = read

  useLayoutEffect(() => {
    if (!readRoot || !authorizationKey) return
    if (readSuspended) {
      setRead((current) => current.isReading ? current : { ...current, isReading: true })
      return
    }

    const request = new AbortController()
    const revision = cacheScope?.revision
    const cacheRevision = cacheScope?.cacheRevision
    function finish(nextResult: SeniorDashboardResult) {
      if (request.signal.aborted || revision !== cacheScope?.revision) return
      const denied = nextResult.kind === 'forbidden' || nextResult.kind === 'unauthenticated'
      // A session pin mismatch is also reported as an error by the dashboard reader.
      const invalidated = denied || nextResult.kind === 'error'
      if (invalidated) cacheScope?.clear()
      // Only the current date is pinned by the session. Historical dates can be restated.
      else if (selection.date === undefined) {
        dashboardReads.set(cacheScope, cacheRevision, cacheKey, nextResult.kind === 'available' ? nextResult : undefined)
      }
      setRead((current) => {
        if (current.selection !== selection) return current
        return {
          selection,
          dates: nextResult.kind === 'available' ? nextResult.referenceDates : denied ? [] : current.dates,
          result: nextResult, isReading: false,
        }
      })
    }
    void readRoot(request.signal, authorizationKey, selection.date, beforeArrival)
      .then(finish, () => finish({ kind: 'error' }))
    return () => request.abort()
  }, [authorizationKey, beforeArrival, cacheKey, cacheScope, readRoot, readSuspended, selection])

  const selectedDate = result.kind === 'available' ? result.data.referenceDate : selection.date
  function load(date?: string) {
    if (!canRead) return
    const previous = dashboardReads.get(cacheScope, cacheKey)
    const cached = date === undefined || date === previous?.data.referenceDate ? previous : undefined
    setRead({ selection: { date }, dates, result: cached ?? { kind: 'loading' }, isReading: true })
  }

  function selectDate(date: string) {
    if (!dates.includes(date) || date === selectedDate && (result.kind === 'available' || result.kind === 'loading')) return
    load(date)
  }

  const onAccessLost = useCallback((kind: 'unauthenticated' | 'forbidden') => {
    cacheScope?.clear()
    setRead((current) => ({ selection: current.selection, dates: [], result: { kind }, isReading: false }))
  }, [cacheScope])

  return <SeniorDashboard result={result} isReading={isReading} referenceDates={dates} selectedDate={selectedDate} onReferenceDateChange={selectDate}
    authorizationKey={authorizationKey} beforeArrival={beforeArrival} readScope={readScope}
    onAccessLost={onAccessLost} onRefresh={() => load(selection.date)} />
}
