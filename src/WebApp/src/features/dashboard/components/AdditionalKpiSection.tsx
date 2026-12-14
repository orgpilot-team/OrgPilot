import { Tooltip } from 'antd'
import { useId } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'
import { usePresentationContext } from '../../../shared/session/PresentationContext'
import type { AdditionalDashboardData } from '../analytics/scoped-dashboard-model'
import { amount, fullDate } from '../analytics/dashboard-format'
import { DashboardChart } from './DashboardTrendPresentation'

export function AdditionalKpiSection({ data, headingLevel = 2 }: {
  data?: AdditionalDashboardData
  headingLevel?: 2 | 3
}) {
  const id = useId()
  const { readSuspended } = usePresentationContext()
  if (readSuspended || !data || data.kind === 'available' && data.items.length === 0) return null
  return <section aria-labelledby={id}>
    <Panel density="compact" surface="raised">
      <SectionHeader id={id} title="شاخص‌های افزوده‌شده" level={headingLevel} />
      {data.kind === 'unavailable' ? <PanelState kind="warning" title="دریافت شاخص‌های افزوده‌شده ممکن نیست" /> : <>
        <p>بازهٔ مشاهده: {fullDate(data.from)} تا {fullDate(data.through)}</p>
        {data.items.map(item => {
          const last = item.points.find(point => point.period === data.through)
          return <section key={item.definition.kpiId} aria-label={item.definition.label}>
            <Tooltip title={item.definition.label} trigger={['hover', 'focus']}>
              <h4 className="didrah-product-chart-title" tabIndex={0}>{item.definition.label}</h4>
            </Tooltip>
            <p>مقدار تاریخ مرجع: {last ? <><bdi dir="ltr">{amount(last.value)}</bdi> {item.definition.unit}</>
              : 'دادهٔ معتبر در دسترس نیست'}</p>
            {item.outcome === 'incomplete' && <p role="status">داده‌های بازه کامل نیستند.</p>}
            {item.charts.length > 0 ? item.charts.map(chart => <DashboardChart key={chart.chartId} chart={chart}
              metadata={item.chartPresentation} />) : <>
              <p role="status">نمودار این شاخص در دسترس نیست.</p>
              {item.points.length > 0 && <details>
                <summary>داده‌ها و شواهد شاخص</summary>
                <table>
                  <caption>{item.definition.label} · {item.definition.unit}</caption>
                  <thead><tr><th scope="col">تاریخ</th><th scope="col">مقدار</th><th scope="col">شناسهٔ شاهد</th></tr></thead>
                  <tbody>{item.points.map(point => <tr key={point.id}>
                    <th scope="row">{fullDate(point.period)}</th><td><bdi dir="ltr">{amount(point.value)}</bdi></td>
                    <td><bdi dir="ltr">{point.id}</bdi></td>
                  </tr>)}</tbody>
                </table>
              </details>}
            </>}
            <details><summary>مشخصات شواهد</summary>
              <p>تعریف: <bdi dir="ltr">{item.definition.definitionId}</bdi></p>
              <p>کوئری: <bdi dir="ltr">{item.queryId}</bdi></p>
            </details>
          </section>
        })}
      </>}
    </Panel>
  </section>
}
