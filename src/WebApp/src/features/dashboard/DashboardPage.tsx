import { useLocation } from 'react-router'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { fetchBackendDashboardRoot, fetchBackendDashboardScope, fetchBackendSeniorDashboard } from './analytics/dashboard-backend-api'
import { fetchScopedDashboard, fetchScopedDashboardRoot } from './analytics/scoped-dashboard-api'
import { OrganizationDashboard } from './senior/OrganizationDashboard'
import { fetchSeniorDashboardMock } from './senior/senior-dashboard-api'
import './dashboard.css'
import { TeamDashboard } from './team/TeamDashboard'
import { UnitDashboard } from './unit/UnitDashboard'

const mockAnalytics = import.meta.env.DEV && import.meta.env.MODE === 'development' &&
  import.meta.env.VITE_DIDRAH_MOCK_ANALYTICS === 'true'

export function DashboardPage() {
  const { managedScopeType, dashboardAccessKey, dashboardScopeId } = usePresentationContext()
  const { search } = useLocation()
  const beforeArrival = mockAnalytics && new URLSearchParams(search).get('didrahDevLateArrival') === 'before'

  switch (managedScopeType) {
    case 'organization':
      return <OrganizationDashboard key={JSON.stringify([dashboardAccessKey, beforeArrival])}
        authorizationKey={dashboardAccessKey} beforeArrival={beforeArrival}
        readRoot={mockAnalytics ? fetchSeniorDashboardMock : fetchBackendSeniorDashboard} readScope={mockAnalytics ? fetchScopedDashboard : fetchBackendDashboardScope} />
    case 'unit':
      return <UnitDashboard key={JSON.stringify([dashboardAccessKey, dashboardScopeId, beforeArrival])}
        scopeId={dashboardScopeId} authorizationKey={dashboardAccessKey} beforeArrival={beforeArrival}
        readUnit={mockAnalytics ? fetchScopedDashboardRoot : fetchBackendDashboardRoot} readScope={mockAnalytics ? fetchScopedDashboard : fetchBackendDashboardScope} />
    case 'team':
      return <TeamDashboard key={JSON.stringify([dashboardAccessKey, dashboardScopeId, beforeArrival])}
        scopeId={dashboardScopeId} authorizationKey={dashboardAccessKey} beforeArrival={beforeArrival}
        readRoot={mockAnalytics ? fetchScopedDashboardRoot : fetchBackendDashboardRoot} />
    default:
      return <PanelState kind="warning" title="داشبورد در دسترس نیست" />
  }
}
