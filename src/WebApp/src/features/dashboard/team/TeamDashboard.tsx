import { useState } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { KpiCard } from '../../../shared/design-system/patterns/kpi/KpiCard'
import { KpiCardRow } from '../../../shared/design-system/patterns/kpi/KpiCardRow'
import { usePresentationContext } from '../../../shared/session/PresentationContext'
import { ScopedDashboardHeader } from '../components/ScopedDashboardHeader'
import { ScopedDashboardStatus } from '../components/ScopedDashboardStatus'
import { ScopedTrendAnalysis } from '../components/ScopedTrendAnalysis'
import { AdditionalKpiSection } from '../components/AdditionalKpiSection'
import type { TrendSelection } from '../components/ScopedTrendAnalysis'
import type { ScopedMetric } from '../analytics/scoped-dashboard-model'
import { useScopedDashboardRoot } from '../scoped-dashboard-read'
import type { ScopedDashboardRootOptions } from '../scoped-dashboard-read'
import { toScopedKpiCard } from '../scoped-kpi-card'
import { TeamWorkload } from './TeamWorkload'
import './team-dashboard.css'

const emptyMetrics: readonly ScopedMetric[] = []

export function TeamDashboard(options: ScopedDashboardRootOptions) {
  const { readSuspended } = usePresentationContext()
  const read = useScopedDashboardRoot(options, readSuspended)
  return <TeamDashboardContent read={read} />
}

export function TeamDashboardContent({ read }: {
  read: Omit<ReturnType<typeof useScopedDashboardRoot>, 'onAccessLost'> &
    Partial<Pick<ReturnType<typeof useScopedDashboardRoot>, 'onAccessLost'>>
}) {
  const { root, date, scope, kind, selectDate, refresh, canRead } = read
  const [trend, setTrend] = useState<TrendSelection>({ range: 30 })
  const metrics = root?.data.metrics ?? emptyMetrics
  const correctedIds = root?.data.correctedMetricIds ?? []

  return (
    <div className="scoped-dashboard team-dashboard" aria-labelledby="team-dashboard-title">
      <ScopedDashboardHeader titleId="team-dashboard-title" scope={scope} date={date} onDateChange={selectDate} root={root} />

      {kind === 'available' ? (
        <section className="team-dashboard-performance" aria-labelledby="team-dashboard-performance-heading">
          <Panel density="compact" surface="raised">
            <SectionHeader id="team-dashboard-performance-heading" level={2} title="عملکرد تیم" />
            {metrics.length > 0 ? <KpiCardRow>
              {metrics.map((metric) => <KpiCard key={metric.id} {...toScopedKpiCard(metric, correctedIds.includes(metric.id))} />)}
            </KpiCardRow> : <PanelState kind="empty" title="شاخصی برای نمایش در این تیم در دسترس نیست" />}
          </Panel>
        </section>
      ) : <Panel><ScopedDashboardStatus kind={kind} onRetry={canRead ? refresh : undefined} /></Panel>}

      <ScopedTrendAnalysis metrics={metrics} selection={trend} onSelectionChange={setTrend} headingLevel={2}
        snapshot={root?.snapshot} onAccessLost={read.onAccessLost} />
      <TeamWorkload workload={root?.workload} loading={kind === 'loading'} />
      <AdditionalKpiSection data={root?.data.additional} />
    </div>
  )
}
