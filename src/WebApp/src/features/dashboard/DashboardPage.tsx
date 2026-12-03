import { useCallback, useEffect, useState } from 'react'
import { useLocation } from 'react-router'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { fetchScopedDashboard, fetchScopedDashboardRoot } from './scoped-dashboard-api'
import { SeniorDashboard } from './senior/SeniorDashboard'
import { fetchSeniorDashboardMock } from './senior/senior-dashboard-api'
import type { SeniorDashboardResult } from './senior/senior-dashboard-model'
import { TeamDashboard } from './team/TeamDashboard'
import { UnitDashboard } from './unit/UnitDashboard'

const mockAnalytics = import.meta.env.DEV && import.meta.env.MODE === 'development' &&
  import.meta.env.VITE_DIDRAH_MOCK_ANALYTICS === 'true'

type DashboardRead = {
  selection: { date?: string }
  dates: readonly string[]
  result: SeniorDashboardResult
}

function OrganizationDashboard({ authorizationKey, beforeArrival }: {
  authorizationKey: string | null
  beforeArrival: boolean
}) {
  const [read, setRead] = useState<DashboardRead>({
    selection: {}, dates: [], result: { kind: mockAnalytics && authorizationKey ? 'loading' : 'unavailable' },
  })
  const { selection, dates, result } = read

  useEffect(() => {
    if (!mockAnalytics || !authorizationKey) return

    const request = new AbortController()
    void fetchSeniorDashboardMock(request.signal, authorizationKey, selection.date, beforeArrival).then((nextResult) => {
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
  }, [authorizationKey, beforeArrival, selection])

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
    authorizationKey={authorizationKey} beforeArrival={beforeArrival} readScope={mockAnalytics ? fetchScopedDashboard : undefined}
    onAccessLost={onAccessLost} onRefresh={refreshDate} />
}

export function DashboardPage() {
  const { managedScopeType, dashboardAccessKey, dashboardScopeId } = usePresentationContext()
  const { search } = useLocation()
  const beforeArrival = mockAnalytics && new URLSearchParams(search).get('didrahDevLateArrival') === 'before'

  switch (managedScopeType) {
    case 'organization':
      return <OrganizationDashboard key={JSON.stringify([dashboardAccessKey, beforeArrival])}
        authorizationKey={dashboardAccessKey} beforeArrival={beforeArrival} />
    case 'unit':
      return <UnitDashboard key={JSON.stringify([dashboardAccessKey, dashboardScopeId, beforeArrival])}
        scopeId={dashboardScopeId} authorizationKey={dashboardAccessKey} beforeArrival={beforeArrival}
        readUnit={mockAnalytics ? fetchScopedDashboardRoot : undefined} readScope={mockAnalytics ? fetchScopedDashboard : undefined} />
    case 'team':
      return <TeamDashboard key={JSON.stringify([dashboardAccessKey, dashboardScopeId, beforeArrival])}
        scopeId={dashboardScopeId} authorizationKey={dashboardAccessKey} beforeArrival={beforeArrival}
        readRoot={mockAnalytics ? fetchScopedDashboardRoot : undefined} />
    default:
      return <PanelState kind="warning" title="داشبورد در دسترس نیست" />
  }
}
