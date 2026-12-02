import { useEffect, useState } from 'react'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { SeniorDashboard } from './senior/SeniorDashboard'
import { fetchSeniorDashboardMock } from './senior/senior-dashboard-api'
import type { SeniorDashboardResult } from './senior/senior-dashboard-model'

const mockAnalytics = import.meta.env.DEV && import.meta.env.MODE === 'development' &&
  import.meta.env.VITE_DIDRAH_MOCK_ANALYTICS === 'true'

function OrganizationDashboard() {
  const [result, setResult] = useState<SeniorDashboardResult>({ kind: mockAnalytics ? 'loading' : 'unavailable' })

  useEffect(() => {
    if (!mockAnalytics) return

    const request = new AbortController()
    void fetchSeniorDashboardMock(request.signal).then((nextResult) => {
      if (!request.signal.aborted) setResult(nextResult)
    })
    return () => request.abort()
  }, [])

  return <SeniorDashboard result={result} />
}

function DashboardUnavailable({ scope }: { scope: string }) {
  return (
    <>
      <h1>داشبورد مدیریتی</h1>
      <p>{scope}</p>
      <PanelState kind="empty" title="داده‌های داشبورد هنوز در دسترس نیست" />
    </>
  )
}

export function DashboardPage() {
  const { managedScopeType } = usePresentationContext()

  switch (managedScopeType) {
    case 'organization':
      return <OrganizationDashboard />
    case 'unit':
      return <DashboardUnavailable scope="واحد" />
    case 'team':
      return <DashboardUnavailable scope="تیم" />
    default:
      return <PanelState kind="warning" title="داشبورد در دسترس نیست" />
  }
}
