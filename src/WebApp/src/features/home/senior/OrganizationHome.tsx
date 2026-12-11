import { ActionTracking } from '../components/action-tracking/ActionTracking'
import { actionTrackingTestData } from '../components/action-tracking/action-tracking.test-data'
import { DecisionImpact } from '../components/decision-impact/DecisionImpact'
import { decisionImpactTestData } from '../components/decision-impact/decision-impact.test-data'
import { DecisionWorklist } from '../components/decision-worklist/DecisionWorklist'
import { decisionWorklistTestData } from '../components/decision-worklist/decision-worklist.test-data'
import { OrganizationalHealthMap } from '../components/organizational-health/OrganizationalHealthMap'
import { organizationalHealthTestData } from '../components/organizational-health/organizational-health.test-data'
import { PrioritiesSignals } from '../components/priorities-signals/PrioritiesSignals'
import { prioritiesSignalsTestData } from '../components/priorities-signals/priorities-signals.test-data'

export function OrganizationHome() {
  return (
    <div className="didrah-home">
      <h1 className="didrah-home__visually-hidden">خانه</h1>
      <OrganizationalHealthMap nodes={organizationalHealthTestData} />
      <PrioritiesSignals signals={prioritiesSignalsTestData} />
      <DecisionWorklist decisions={decisionWorklistTestData} />
      <ActionTracking actions={actionTrackingTestData} />
      <DecisionImpact decisions={decisionImpactTestData} />
    </div>
  )
}
