import { Link } from 'react-router'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { HomeReadNotice } from '../HomeReadNotice'
import { useHomeRead } from '../use-home-read'
import { ActionTracking } from '../components/action-tracking/ActionTracking'
import { DecisionImpact } from '../components/decision-impact/DecisionImpact'
import { DecisionWorklist } from '../components/decision-worklist/DecisionWorklist'
import { OrganizationalHealthMap } from '../components/organizational-health/OrganizationalHealthMap'
import { PrioritiesSignals } from '../components/priorities-signals/PrioritiesSignals'
import { readDecisionDetails, readHomeDecisions, readHomeHealth, readHomeSignals, readImpactDetails } from './home-api'
import type { HomeDashboard } from './home-api'
import { mapActions } from './home-actions'
import { mapDecision, mapDecisionDetails } from './home-decisions'
import { mapImpactCard, mapImpactDetails } from './home-impact'
import { mapHealth, mapSignals } from './home-monitoring'

function project<T>(map: () => T) {
  try {
    return { data: map() }
  } catch (error) {
    return { state: <HomeReadNotice read={{ kind: 'error', error }} /> }
  }
}

export function OrganizationHome({ dashboard, managerId }: { dashboard: HomeDashboard; managerId: string }) {
  const pin = dashboard.snapshotId
  const health = useHomeRead(pin, async signal => mapHealth(await readHomeHealth(dashboard, signal)))
  const signals = useHomeRead(pin, async signal => mapSignals(await readHomeSignals(dashboard, managerId, signal)))
  const worklist = useHomeRead(pin, signal => readHomeDecisions(dashboard, signal))

  const healthState = health.kind !== 'ready' ? <HomeReadNotice read={health} /> : undefined
  const signalState = signals.kind !== 'ready' ? <HomeReadNotice read={signals} /> : signals.value.counts === null ?
    <PanelState kind="warning" title="داده‌های سیگنال در دسترس نیست" /> : undefined
  const listState = worklist.kind !== 'ready' ? <HomeReadNotice read={worklist} /> : undefined
  const items = worklist.kind === 'ready' ? worklist.value.decisions : []
  const decisions = project(() => items.map(mapDecision))
  const actions = project(() => mapActions(items))
  const impact = project(() => items.map(mapImpactCard).filter(card => card !== null))
  const impactState = worklist.kind === 'ready' && 'impactError' in worklist.value
    ? <HomeReadNotice read={{ kind: 'error', error: worklist.value.impactError }} /> : listState

  return (
    <div className="didrah-home">
      <h1 className="didrah-home__visually-hidden">خانه</h1>
      <OrganizationalHealthMap nodes={health.kind === 'ready' ? health.value : undefined} state={healthState} />
      <PrioritiesSignals signals={signals.kind === 'ready' ? signals.value.signals : undefined}
        totals={signals.kind === 'ready' ? signals.value.counts ?? undefined : undefined}
        bounded={signals.kind === 'ready' && signals.value.bounded} state={signalState} />
      <DecisionWorklist decisions={decisions.data} state={listState ?? decisions.state}
        loadDetails={async (id, signal) => mapDecisionDetails(await readDecisionDetails(id, signal))}
        actions={<Link to="/?view=worklist">عملیات تصمیم‌ها و اقدامات</Link>} />
      <ActionTracking actions={actions.data} state={listState ?? actions.state} />
      <DecisionImpact decisions={impact.data} state={impactState ?? impact.state}
        loadDetails={async (decision, assessmentId, signal) => mapImpactDetails(decision,
          await readImpactDetails(dashboard, decision.id, assessmentId, signal))} />
    </div>
  )
}
