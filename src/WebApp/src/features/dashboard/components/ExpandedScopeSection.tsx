import { CloseOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import type { ReactNode, Ref } from 'react'
import { Panel } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { KpiCard } from '../../../shared/design-system/patterns/kpi/KpiCard'
import { KpiCardRow } from '../../../shared/design-system/patterns/kpi/KpiCardRow'
import type { AnalyticalSnapshot, ScopeEntry } from '../analytics/dashboard-analytics-model'
import type { ScopedDashboardResult } from '../analytics/scoped-dashboard-model'
import { toScopedKpiCard } from '../scoped-kpi-card'
import { fullDate } from '../analytics/dashboard-format'
import { ScopedTrendAnalysis } from './ScopedTrendAnalysis'
import { AdditionalKpiSection } from './AdditionalKpiSection'
import type { TrendSelection } from './ScopedTrendAnalysis'
import './organizational-explorer.css'

export function ExpandedScopeSection({ id, scope, path, date, headingRef, result, selection, onSelectionChange, snapshot, onAccessLost,
  onClose, onRetry, navigation }: {
  id: string
  scope: ScopeEntry
  path: readonly string[]
  date: string
  snapshot: AnalyticalSnapshot
  onAccessLost?: (kind: 'unauthenticated' | 'forbidden') => void
  headingRef: Ref<HTMLHeadingElement>
  result: ScopedDashboardResult | undefined
  selection: TrendSelection
  onSelectionChange: (selection: TrendSelection) => void
  onClose: () => void
  onRetry: () => void
  navigation?: ReactNode
}) {
  const headingId = `${id}-heading`
  const data = result?.kind === 'available' ? result.data : undefined
  const status = result?.kind

  return (
    <section id={id} className="dashboard-scope-layer" aria-labelledby={headingId}>
      <Panel density="compact" surface="raised">
        <header className="dashboard-scope-header">
          <div>
            <ol className="dashboard-scope-path" aria-label="مسیر سازمانی">
              {path.map((name, index) => <li key={index}>{name}</li>)}
            </ol>
            <h2 id={headingId} ref={headingRef} tabIndex={-1}>{scope.name}</h2>
            <p>تاریخ مرجع <time dateTime={date}>{fullDate(date)}</time></p>
          </div>
          <Button icon={<CloseOutlined aria-hidden="true" />} aria-label={`بستن ${scope.name}`} onClick={onClose}>بستن</Button>
        </header>
      </Panel>
      {!status && <PanelState kind="loading" title="در حال بارگیری عملکرد این حوزه" />}
      {status === 'unavailable' && <PanelState kind="warning" title="داده‌های این حوزه در دسترس نیست"
        action={<Button onClick={onRetry}>تلاش دوباره</Button>} />}
      {status === 'inactive' && <PanelState kind="empty" title="این حوزه در تاریخ مرجع در دسترس نیست" />}
      {status === 'forbidden' && <PanelState kind="warning" title="دسترسی به داده‌های این حوزه مجاز نیست" />}
      {status === 'unauthenticated' && <PanelState kind="warning" title="نشست پایان یافته است. دوباره وارد شوید." />}
      {(status === 'error' || status === 'conflict') && <PanelState kind="error"
        title={status === 'conflict' ? 'نسخهٔ داده‌ها تغییر کرده است' : 'خطا در دریافت داده‌های این حوزه'}
        action={<Button onClick={onRetry}>تلاش دوباره</Button>} />}
      {data && (data.metrics.length > 0 ? <>
        <KpiCardRow>
          {data.metrics.map((metric) => (
            <KpiCard key={metric.id} {...toScopedKpiCard(metric, data.correctedMetricIds.includes(metric.id))} />
          ))}
        </KpiCardRow>
        <ScopedTrendAnalysis metrics={data.metrics} selection={selection} onSelectionChange={onSelectionChange}
          snapshot={snapshot} onAccessLost={onAccessLost} />
      </> : <PanelState kind="empty" title="شاخصی برای نمایش در این حوزه در دسترس نیست" />)}
      <AdditionalKpiSection data={data?.additional} headingLevel={3} />
      {navigation}
    </section>
  )
}
