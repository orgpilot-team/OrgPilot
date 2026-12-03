import { useCallback, useEffect, useState } from 'react'
import type { ScopedDashboardReader } from '../analytics/scoped-dashboard-api'
import { SeniorDashboard } from './SeniorDashboard'
import type { fetchSeniorDashboardMock } from './senior-dashboard-api'
import type { SeniorDashboardResult } from './senior-dashboard-model'

type DashboardRead = {
  selection: { date?: string }
  dates: readonly string[]
  result: SeniorDashboardResult
}

export function OrganizationDashboard({ authorizationKey, beforeArrival, readRoot, readScope }: {
  authorizationKey: string | null
  beforeArrival: boolean
  readRoot: typeof fetchSeniorDashboardMock | undefined
  readScope: ScopedDashboardReader | undefined
}) {
  const [read, setRead] = useState<DashboardRead>({
    selection: {}, dates: [], result: { kind: readRoot && authorizationKey ? 'loading' : 'unavailable' },
  })
  const { selection, dates, result } = read

  useEffect(() => {
    if (!readRoot || !authorizationKey) return

    const request = new AbortController()
    void readRoot(request.signal, authorizationKey, selection.date, beforeArrival).then((nextResult) => {
      if (request.signal.aborted) return
      setRead((current) => {
        if (current.selection !== selection) return current
        const keepDates = nextResult.kind !== 'forbidden' && nextResult.kind !== 'unauthenticated'
        return {
          selection,
          dates: nextResult.kind === 'available' ? nextResult.referenceDates : keepDates ? current.dates : [],
          result: nextResult,
        }
      })
    })
    return () => request.abort()
  }, [authorizationKey, beforeArrival, readRoot, selection])

  const selectedDate = result.kind === 'available' ? result.data.referenceDate : selection.date
  function selectDate(date: string) {
    if (!dates.includes(date) || date === selectedDate && (result.kind === 'available' || result.kind === 'loading')) return
    setRead({ selection: { date }, dates, result: { kind: 'loading' } })
  }

  const onAccessLost = useCallback((kind: 'unauthenticated' | 'forbidden') => {
    setRead((current) => ({ selection: current.selection, dates: [], result: { kind } }))
  }, [])

  function refreshDate() {
    setRead({ selection: { date: selectedDate }, dates, result: { kind: 'loading' } })
  }

  return <SeniorDashboard result={result} referenceDates={dates} selectedDate={selectedDate} onReferenceDateChange={selectDate}
    authorizationKey={authorizationKey} beforeArrival={beforeArrival} readScope={readScope}
    onAccessLost={onAccessLost} onRefresh={refreshDate} />
}
