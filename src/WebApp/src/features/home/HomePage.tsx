import { usePresentationContext } from '../../shared/session/PresentationContext'
import { OperationalDecisionWorklist } from './components/decision-worklist/OperationalDecisionWorklist'
import { OrganizationHome, ScopePriorities } from './senior/OrganizationHome'
import './home.css'

export function HomePage() {
  const { accountSession, dashboardAccessKey, readSuspended } = usePresentationContext()
  const managerId = accountSession?.managerId
  const dashboard = accountSession?.dashboard
  if (!managerId || !dashboardAccessKey || dashboard?.role !== 'seniorManager' || dashboard.managedScopeType !== 'organization') {
    return managerId && dashboardAccessKey && dashboard && !readSuspended ?
        <ScopePriorities key={dashboardAccessKey} dashboard={dashboard} managerId={managerId} /> : <OperationalDecisionWorklist />
  }
  return <OrganizationHome key={dashboardAccessKey} dashboard={dashboard} managerId={managerId}
    readSuspended={readSuspended} />
}
