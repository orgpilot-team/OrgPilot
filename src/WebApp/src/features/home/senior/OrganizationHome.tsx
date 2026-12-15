import { Link } from 'react-router'
import { useState } from 'react'
import type { ReactNode } from 'react'
import { Alert } from '../../../shared/design-system/patterns/Alert'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { PersianDatePicker } from '../../../shared/design-system/patterns/PersianDatePicker'
import { fullDate } from '../../../shared/design-system/patterns/reference-date-format'
import { readDashboardReferenceDates } from '../../dashboard/analytics/dashboard-backend-api'
import { HomeReadNotice } from '../HomeReadNotice'
import { useHomeRead } from '../use-home-read'
import type { HomeRead } from '../use-home-read'
import { ActionTracking } from '../components/action-tracking/ActionTracking'
import { DecisionImpact } from '../components/decision-impact/DecisionImpact'
import { DecisionWorklist } from '../components/decision-worklist/DecisionWorklist'
import { OrganizationalHealthMap } from '../components/organizational-health/OrganizationalHealthMap'
import { PrioritiesSignals } from '../components/priorities-signals/PrioritiesSignals'
import { readDecisionDetails, readHomeDecisions, readHomeHealth, readHomeSignals, readImpactDetails } from './home-api'
import type { HomeDashboard, HomeReferenceDate } from './home-api'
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

export function OrganizationHome({ dashboard, managerId, readSuspended }: {
  dashboard: HomeDashboard
  managerId: string
  readSuspended: boolean
}) {
  const [chosenDay, setChosenDay] = useState<string>()
  const discovery = useHomeRead(readSuspended ? null : dashboard.snapshotId,
    signal => readDashboardReferenceDates(dashboard, signal))
  const available = discovery.kind === 'ready' ? discovery.value : undefined
  const date = available?.dates.get(chosenDay ?? '') ?? (available && available.dates.get(available.cutoff))

  return (
    <div className="didrah-home">
      <header className="didrah-home__header">
        <div>
          <h1>خانه</h1>
          {date && <p>داده‌های تحلیلی تا <time dateTime={date.dataThrough}>{fullDate(date.dataThrough)}</time></p>}
        </div>
        {available && date && <PersianDatePicker date={date.dataThrough} dates={[...available.dates.keys()]}
          onChange={day => { if (available.dates.has(day) && day <= available.cutoff) setChosenDay(day) }} />}
      </header>
      {date ? <HomeMonitoring key={`${date.dataThrough}:${date.snapshot.id}`} dashboard={dashboard}
        managerId={managerId} date={date} />
        : discovery.kind !== 'ready' ? <HomeReadNotice read={discovery} />
        : <PanelState kind="warning" title="تاریخ داده‌های تحلیلی در دسترس نیست" />}
    </div>
  )
}

function HomeMonitoring({ dashboard, managerId, date }: {
  dashboard: HomeDashboard
  managerId: string
  date: HomeReferenceDate
}) {
  const health = useHomeRead(date.snapshot.id, async signal => mapHealth(await readHomeHealth(dashboard, signal, date)))
  const signals = useHomeRead(date.snapshot.id,
    async signal => mapSignals(await readHomeSignals(dashboard, managerId, signal, date)))

  const signalWarning = signals.kind === 'ready' && signals.value.counts === null
    ? <PanelState kind="warning" title="داده‌های سیگنال در دسترس نیست" /> : undefined
  return <>
    <OrganizationalHealthMap nodes={health.kind === 'ready' ? health.value : undefined}
      state={sectionState(health, <HomeHealthLoading />)} />
    <PrioritiesSignals signals={signals.kind === 'ready' ? signals.value.signals : undefined}
      totals={signals.kind === 'ready' ? signals.value.counts ?? undefined : undefined}
      bounded={signals.kind === 'ready' && signals.value.bounded}
      state={sectionState(signals, <HomeListLoading summaryCount={3} />) ?? signalWarning} />
    {date.snapshot.id === dashboard.snapshotId ? <CurrentHomeOperations dashboard={dashboard} />
      : <Alert title="تصمیم‌ها، پیگیری اقدامات و اثر تصمیم فقط در نمای جاری نمایش داده می‌شوند." />}
  </>
}

function CurrentHomeOperations({ dashboard }: { dashboard: HomeDashboard }) {
  const worklist = useHomeRead(dashboard.snapshotId, signal => readHomeDecisions(dashboard, signal))
  if (worklist.kind === 'ready' && worklist.value.operationalDataAvailable !== true) {
    const title = worklist.value.operationalDataAvailable === false
      ? 'تصمیم‌ها، پیگیری اقدامات و اثر تصمیم در این محیط ارائه نمی‌شوند.'
      : 'وضعیت دسترسی به داده‌های عملیاتی مشخص نیست.'
    return <Alert title={title} />
  }
  const items = worklist.kind === 'ready' ? worklist.value.decisions : undefined
  const decisions = items && project(() => items.map(mapDecision))
  const actions = items && project(() => mapActions(items))
  const impact = items && project(() => items.map(mapImpactCard).filter(card => card !== null))
  const impactState = worklist.kind === 'ready' && 'impactError' in worklist.value
    ? <HomeReadNotice read={{ kind: 'error', error: worklist.value.impactError }} />
    : sectionState(worklist, <HomeListLoading summaryCount={5} />) ?? impact?.state

  return (
    <>
      <DecisionWorklist decisions={decisions?.data}
        state={sectionState(worklist, <HomeListLoading summaryCount={3} />) ?? decisions?.state}
        loadDetails={async (id, signal) => mapDecisionDetails(await readDecisionDetails(id, signal))}
        actions={<Link to="/?view=worklist">عملیات تصمیم‌ها و اقدامات</Link>} />
      <ActionTracking actions={actions?.data}
        state={sectionState(worklist, <HomeListLoading summaryCount={4} />) ?? actions?.state} />
      <DecisionImpact decisions={impact?.data} state={impactState}
        loadDetails={async (decision, assessmentId, signal) => mapImpactDetails(decision,
          await readImpactDetails(dashboard, decision.id, assessmentId, signal))} />
    </>
  )
}
