import { ReviewEvidence } from './ReviewEvidence'
import { OperationalDecisionWorklist } from '../components/decision-worklist/OperationalDecisionWorklist'
import { WeeklyMonitoring } from './WeeklyMonitoring'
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
import { readDecisionDetails, readHomeDecisions, readHomeReview, readHomeSignals, readImpactDetails } from './home-api'
import type { HomeDashboard, HomeReferenceDate } from './home-api'
import { mapActions } from './home-actions'
import { mapDecision, mapDecisionDetails } from './home-decisions'
import { mapImpactCard, mapImpactDetails } from './home-impact'
import { reviewTree, mapSignals } from './home-monitoring'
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
          {date && <p>{date.snapshot.id === dashboard.snapshotId ? 'آخرین وضعیت سازمان تا ' : 'نمای تاریخی سازمان تا '}<time dateTime={date.dataThrough}>{fullDate(date.dataThrough)}</time></p>}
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

export function ScopePriorities({ dashboard, managerId }: { dashboard: HomeDashboard; managerId: string }) {
  const review = useHomeRead(dashboard.snapshotId, signal => readHomeReview(dashboard, managerId, signal))
  const feed = useHomeRead(dashboard.snapshotId, async signal =>
    mapSignals(await readHomeSignals(dashboard, managerId, signal)))
  const data = review.kind === 'ready' ? review.value : undefined
  const items = feed.kind === 'ready' ? feed.value : undefined
  const unit = dashboard.managedScopeType === 'unit'
  const tree = unit && data ? project(() => reviewTree(data)) : undefined
  return <div className="didrah-home">
    {unit && <OrganizationalHealthMap nodes={tree?.data}
      state={tree?.state ?? sectionState(review, <HomeHealthLoading />)} />}
    <OperationalDecisionWorklist />
    <PrioritiesSignals observations={review.kind === 'ready' ? <ReviewEvidence data={review.value} /> : <HomeReadNotice read={review} />}
      signals={items?.signals.map(item => ({
        ...item, scope: data?.nodes.find(node => node.id === item.scope)?.displayName ?? item.scope,
      }))} totals={items?.counts ?? undefined} bounded={items?.bounded}
      state={sectionState(feed, <HomeListLoading summaryCount={3} />) ??
        (items?.counts === null ? <PanelState kind="warning" title="داده‌های سیگنال در دسترس نیست" /> : undefined)} />
  </div>
}

function HomeMonitoring({ dashboard, managerId, date }: {
  dashboard: HomeDashboard
  managerId: string
  date: HomeReferenceDate
}) {
  const health = useHomeRead(date.snapshot.id, signal => readHomeReview(dashboard, managerId, signal, date))
  const signals = useHomeRead(date.snapshot.id,
    async signal => mapSignals(await readHomeSignals(dashboard, managerId, signal, date)))

  const tree = health.kind === 'ready' ? project(() => reviewTree(health.value)) : undefined
  const signalWarning = signals.kind === 'ready' && signals.value.counts === null
    ? <PanelState kind="warning" title="داده‌های سیگنال در دسترس نیست" /> : undefined
  return <>
    <OrganizationalHealthMap nodes={tree?.data}
      state={tree?.state ?? sectionState(health, <HomeHealthLoading />)} />
    <PrioritiesSignals observations={health.kind === 'ready' ? <ReviewEvidence data={health.value} /> : undefined}
      signals={signals.kind === 'ready' ? signals.value.signals : undefined}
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
    return worklist.value.operationalDataAvailable === false ? <WeeklyMonitoring />
      : <Alert title="وضعیت دسترسی به داده‌های عملیاتی مشخص نیست." />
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
        />
      <ActionTracking actions={actions?.data}
        state={sectionState(worklist, <HomeListLoading summaryCount={4} />) ?? actions?.state} />
      <DecisionImpact decisions={impact?.data} state={impactState}
        loadDetails={async (decision, assessmentId, signal) => mapImpactDetails(decision,
          await readImpactDetails(dashboard, decision.id, assessmentId, signal))} />
    </>
  )
}
