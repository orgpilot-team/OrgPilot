import { useState } from 'react'
import { amount } from '../analytics/dashboard-format'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { KpiCard } from '../../../shared/design-system/patterns/kpi/KpiCard'
import { KpiCardRow } from '../../../shared/design-system/patterns/kpi/KpiCardRow'
import { usePresentationContext } from '../../../shared/session/PresentationContext'
import { OrganizationalExplorer } from '../OrganizationalExplorer'
import { ScopedDashboardHeader } from '../components/ScopedDashboardHeader'
import { ScopedDashboardStatus } from '../components/ScopedDashboardStatus'
import { ScopedTrendAnalysis } from '../components/ScopedTrendAnalysis'
import { AdditionalKpiSection } from '../components/AdditionalKpiSection'
import type { TrendSelection } from '../components/ScopedTrendAnalysis'
import type { fetchScopedDashboardRoot, ScopedDashboardReader } from '../analytics/scoped-dashboard-api'
import type { ScopedMetric } from '../analytics/scoped-dashboard-model'
import { useScopedDashboardRoot } from '../scoped-dashboard-read'
import { toScopedKpiCard } from '../scoped-kpi-card'
import './unit-dashboard.css'

const emptyMetrics: readonly ScopedMetric[] = []

export function UnitDashboard({ scopeId, authorizationKey, beforeArrival, readUnit, readScope }: {
  scopeId: string | null
  authorizationKey: string | null
  beforeArrival: boolean
  readUnit: typeof fetchScopedDashboardRoot | undefined
  readScope: ScopedDashboardReader | undefined
}) {
  const { readSuspended } = usePresentationContext()
  const { root, date, scope, kind, selectDate, refresh, canRead, onAccessLost } = useScopedDashboardRoot({
    scopeId, authorizationKey, beforeArrival, readRoot: readUnit,
  }, readSuspended)
  const [trend, setTrend] = useState<TrendSelection>({ range: 30 })
  const metrics = root?.data.metrics ?? emptyMetrics
  const correctedIds = root?.data.correctedMetricIds ?? []

  return (
    <div className="scoped-dashboard unit-dashboard" aria-labelledby="unit-dashboard-title">
      <ScopedDashboardHeader titleId="unit-dashboard-title" scope={scope} date={date} onDateChange={selectDate} root={root} />

      {kind === 'available' ? (
        <section aria-labelledby="unit-dashboard-performance-heading">
          <Panel density="compact" surface="raised">
            <SectionHeader id="unit-dashboard-performance-heading" level={2} title="عملکرد واحد" />
            {metrics.length > 0 ? <KpiCardRow>
              {metrics.map((metric) => <KpiCard key={metric.id} {...toScopedKpiCard(metric, correctedIds.includes(metric.id))} />)}
            </KpiCardRow> : <PanelState kind="empty" title="شاخصی برای نمایش در این واحد در دسترس نیست" />}
          </Panel>
        </section>
      ) : <Panel><ScopedDashboardStatus kind={kind} onRetry={canRead ? refresh : undefined} /></Panel>}

      {root?.salesTarget && <Panel density="compact">
        <SectionHeader level={2} title="تحقق هدف فروش" />
        {root.salesTarget.outcome === 'available' ? <dl>
          <div><dt>درآمد خالص ماه</dt><dd>{amount(root.salesTarget.netRevenueMillionToman!)} میلیون تومان</dd></div>
          <div><dt>تحقق هدف متناسب</dt><dd>{amount(root.salesTarget.proportionalTargetAttainmentPct!)}٪</dd></div>
        </dl> : <PanelState kind="empty" title="هدف فروش در دسترس نیست" />}
      </Panel>}
      <ScopedTrendAnalysis metrics={metrics} selection={trend} onSelectionChange={setTrend} headingLevel={2}
        snapshot={root?.snapshot} onAccessLost={onAccessLost} />
      <AdditionalKpiSection data={root?.data.additional} />
      {scope && <div className="unit-dashboard-explorer" hidden={!root}>
        <OrganizationalExplorer scopes={root?.data.children} rootName={scope.name} title="کاوش واحدهای سازمانی"
          snapshot={root?.snapshot} authorizationKey={authorizationKey} beforeArrival={beforeArrival} readScope={readScope}
          onAccessLost={onAccessLost} onRefresh={refresh} />
      </div>}
    </div>
  )
}
