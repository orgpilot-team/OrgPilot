import { Link } from 'react-router'
import type { ReactNode } from 'react'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { HomeReadNotice } from '../HomeReadNotice'
import { useHomeRead } from '../use-home-read'
import type { HomeRead } from '../use-home-read'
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
import { HomeHealthLoading, HomeListLoading } from './HomeSectionLoading'

function project<T>(map: () => T) {
  try {
    return { data: map() }
  } catch (error) {
    return { state: <HomeReadNotice read={{ kind: 'error', error }} /> }
  }
}

function sectionState(read: HomeRead<unknown>, loading: ReactNode) {
  if (read.kind === 'loading') return loading
  if (read.kind === 'error') return <HomeReadNotice read={read} />
}

export function OrganizationHome({ dashboard, managerId }: { dashboard: HomeDashboard; managerId: string }) {
  const pin = dashboard.snapshotId
  const health = useHomeRead(pin, async signal => mapHealth(await readHomeHealth(dashboard, signal)))
  const signals = useHomeRead(pin, async signal => mapSignals(await readHomeSignals(dashboard, managerId, signal)))
  const worklist = useHomeRead(pin, signal => readHomeDecisions(dashboard, signal))

  const signalWarning = signals.kind === 'ready' && signals.value.counts === null
    ? <PanelState kind="warning" title="داده‌های سیگنال در دسترس نیست" /> : undefined
  const items = worklist.kind === 'ready' ? worklist.value.decisions : undefined
  const decisions = items && project(() => items.map(mapDecision))
  const actions = items && project(() => mapActions(items))
  const impact = items && project(() => items.map(mapImpactCard).filter(card => card !== null))
  const impactState = worklist.kind === 'ready' && 'impactError' in worklist.value
    ? <HomeReadNotice read={{ kind: 'error', error: worklist.value.impactError }} />
    : sectionState(worklist, <HomeListLoading summaryCount={5} />) ?? impact?.state

  return (
    <div className="didrah-home">
      <h1 className="didrah-home__visually-hidden">خانه</h1>
      <OrganizationalHealthMap nodes={health.kind === 'ready' ? health.value : undefined}
        state={sectionState(health, <HomeHealthLoading />)} />
      <PrioritiesSignals signals={signals.kind === 'ready' ? signals.value.signals : undefined}
        totals={signals.kind === 'ready' ? signals.value.counts ?? undefined : undefined}
        bounded={signals.kind === 'ready' && signals.value.bounded}
        state={sectionState(signals, <HomeListLoading summaryCount={3} />) ?? signalWarning} />
      <DecisionWorklist decisions={decisions?.data}
        state={sectionState(worklist, <HomeListLoading summaryCount={3} />) ?? decisions?.state}
        loadDetails={async (id, signal) => mapDecisionDetails(await readDecisionDetails(id, signal))}
        actions={<Link to="/?view=worklist">عملیات تصمیم‌ها و اقدامات</Link>} />
      <ActionTracking actions={actions?.data}
        state={sectionState(worklist, <HomeListLoading summaryCount={4} />) ?? actions?.state} />
      <DecisionImpact decisions={impact?.data} state={impactState}
        loadDetails={async (decision, assessmentId, signal) => mapImpactDetails(decision,
          await readImpactDetails(dashboard, decision.id, assessmentId, signal))} />
    </div>
  )
}
