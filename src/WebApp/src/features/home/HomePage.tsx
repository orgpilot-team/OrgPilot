import { Link, useSearchParams } from 'react-router'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { OperationalDecisionWorklist } from './components/decision-worklist/OperationalDecisionWorklist'
import { OrganizationHome } from './senior/OrganizationHome'
import './home.css'

export function HomePage() {
  const { accountSession, dashboardAccessKey, readSuspended } = usePresentationContext()
  const [params] = useSearchParams()
  const managerId = accountSession?.managerId
  const dashboard = accountSession?.dashboard
  if (!managerId || !dashboardAccessKey || dashboard?.role !== 'seniorManager' || dashboard.managedScopeType !== 'organization') {
    return <OperationalDecisionWorklist />
  }
  if (params.get('view') === 'worklist') return <>
    <Link to="/">بازگشت به نمای پایش خانه</Link>
    <OperationalDecisionWorklist />
  </>
  return <OrganizationHome key={dashboardAccessKey} dashboard={dashboard} managerId={managerId}
    readSuspended={readSuspended} />
}
