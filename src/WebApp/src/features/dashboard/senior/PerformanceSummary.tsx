import { ArrowDownOutlined, AimOutlined } from '@ant-design/icons'
import { Skeleton } from 'antd'
import type { CSSProperties } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import type { KpiResult } from '../analytics/dashboard-analytics-model'
import { amount, missingKpiLabel } from '../analytics/dashboard-format'
import type { FinancialPerformanceData, OperationalPerformanceData } from './senior-dashboard-model'

const compactSkeleton = { paragraph: { marginBlock: 0 } }
const metricSkeleton = { paragraph: { marginBlock: '0.375rem' } }

function percentageUnit(unit: string) {
  return unit === 'درصد' || unit === '٪' || unit === '%'
}

function KpiValue({ value, unit }: { value: string | number; unit?: string }) {
  const percent = unit !== undefined && percentageUnit(unit)
  return <><bdi dir="ltr">{amount(value)}{percent ? '٪' : ''}</bdi>{unit && !percent && <> {unit}</>}</>
}

function KpiObservation({ result, unit }: { result: KpiResult; unit?: string }) {
  return result.status === 'available' ? <KpiValue value={result.value} unit={unit} />
    : <span className="senior-dashboard-kpi-context">{missingKpiLabel(result.status)}</span>
}

function AttainmentRing({ result, target, unit }: { result: KpiResult; target: number | null; unit: string }) {
  const actual = result.status === 'available' ? Number(result.value) : null
  const upper = actual !== null && target !== null ? Math.max(target, Math.ceil(actual / 25) * 25) : 0
  const showRing = actual !== null && actual >= 0 && target !== null && target >= 0 && upper > 0 && percentageUnit(unit)
  const expanded = showRing && upper > target
  const ringStyle = showRing ? {
    '--ring-sweep': (actual / upper * 360) + 'deg',
    '--ring-target': (target / upper * 360) + 'deg',
  } as CSSProperties : undefined

  return (
    <div className="senior-dashboard-attainment">
      <div className="senior-dashboard-ring" data-expanded={expanded || undefined} style={ringStyle}>
        <span className="senior-dashboard-ring-track" aria-hidden="true" />
        {showRing && <span className="senior-dashboard-ring-fill" aria-hidden="true" />}
        {expanded && <span className="senior-dashboard-ring-target" aria-hidden="true" />}
        <div className="senior-dashboard-ring-label">
          <strong><KpiObservation result={result} unit={unit} /></strong>
          <span>تحقق هدف درآمد ماه</span>
        </div>
      </div>
      {target !== null && <div className="senior-dashboard-ring-caption">
        <span><AimOutlined aria-hidden="true" /> هدف <KpiValue value={target} unit={unit} /></span>
        {expanded && <span>مقیاس تا <KpiValue value={upper} unit={unit} /></span>}
      </div>}
    </div>
  )
}

function FinancialPerformance({ data, loading }: { data: FinancialPerformanceData | undefined; loading: boolean }) {
  return (
    <section className="senior-dashboard-financial" aria-labelledby="senior-dashboard-financial-heading">
      <Panel density="compact" surface={data || loading ? 'raised' : 'base'}>
        <SectionHeader id="senior-dashboard-financial-heading" title="عملکرد مالی و تجاری" level={2} />
        {data ? <div className="senior-dashboard-financial-grid">
          <div className="senior-dashboard-financial-values">
            <div>
              <h3>درآمد خالص روزانه</h3>
              <strong className="senior-dashboard-revenue"><KpiObservation result={data.revenue} /></strong>
              {data.revenue.status === 'available' && <span className="senior-dashboard-kpi-context">{data.revenueUnit}</span>}
            </div>
            <div>
              <h3>تعداد سفارش‌ها</h3>
              <strong><KpiObservation result={data.orders} /></strong>
              <span className="senior-dashboard-kpi-context">
                {data.orderBaseline !== null ? <>خط مبنا <KpiValue value={data.orderBaseline} unit={data.ordersUnit} /></>
                  : data.orders.status === 'available' && data.ordersUnit}
              </span>
            </div>
          </div>
          <div className="senior-dashboard-financial-target">
            <AttainmentRing result={data.attainment} target={data.attainmentTarget} unit={data.attainmentUnit} />
            {data.attainment.status === 'available' && data.threshold && (
              <span className="senior-dashboard-threshold" data-status={data.threshold.status}>
                <ArrowDownOutlined aria-hidden="true" /> {data.threshold.atThreshold ? 'در آستانهٔ' : 'کمتر از آستانهٔ'}{' '}
                <KpiValue value={data.threshold.value} unit={data.attainmentUnit} />
              </span>
            )}
          </div>
        </div> : loading ? (
          <div className="senior-dashboard-financial-grid" aria-hidden="true">
            <div className="senior-dashboard-financial-values">
              <div><Skeleton title={false} paragraph={{ rows: 2, width: ['70%', '46%'] }} styles={compactSkeleton} /></div>
              <div><Skeleton title={false} paragraph={{ rows: 2, width: ['55%', '35%'] }} styles={compactSkeleton} /></div>
            </div>
            <div className="senior-dashboard-financial-target">
              <div className="senior-dashboard-attainment">
                <div className="senior-dashboard-ring"><span className="senior-dashboard-ring-track" /></div>
                <div className="senior-dashboard-ring-caption">
                  <Skeleton style={{ width: '4rem' }} title={false} paragraph={{ rows: 1 }} styles={compactSkeleton} />
                </div>
              </div>
            </div>
          </div>
        ) : <p>داده‌ای برای نمایش وجود ندارد.</p>}
      </Panel>
    </section>
  )
}

function OnTimeDelivery({ delivery, deliveryTarget: target, deliveryUnit: unit, deliveryStatus, onTime, delivered }: Pick<
  OperationalPerformanceData, 'delivery' | 'deliveryTarget' | 'deliveryUnit' | 'deliveryStatus' | 'onTime' | 'delivered'
>) {
  const actual = delivery.status === 'available' ? Number(delivery.value) : null
  const showTrack = actual !== null && actual >= 0 && actual <= 100 &&
    target !== null && target >= 0 && target <= 100 && percentageUnit(unit)

  return (
    <div className="senior-dashboard-delivery" data-status={delivery.status === 'available' ? deliveryStatus ?? undefined : undefined}>
      <h3>تحویل به‌موقع</h3>
      <div className="senior-dashboard-delivery-values">
        <strong><KpiObservation result={delivery} unit={unit} /></strong>
        {target !== null && <span>هدف <KpiValue value={target} unit={unit} /></span>}
      </div>
      {showTrack && <div
        className="senior-dashboard-delivery-track"
        style={{ '--actual': actual + '%', '--target': target + '%' } as CSSProperties}
        dir="ltr"
        aria-hidden="true"
      >
        <span className="senior-dashboard-delivery-fill" />
        <span className="senior-dashboard-delivery-marker" />
      </div>}
      {onTime !== null && delivered !== null && <span className="senior-dashboard-kpi-context">
        {amount(onTime)} از {amount(delivered)} تحویل به‌موقع
      </span>}
      {onTime === null && delivered === 0 && <span className="senior-dashboard-kpi-context">{amount(delivered)} تحویل ثبت‌شده</span>}
    </div>
  )
}

function OperationalPerformance({ data, loading }: { data: OperationalPerformanceData | undefined; loading: boolean }) {
  return (
    <section className="senior-dashboard-operations" aria-labelledby="senior-dashboard-operations-heading">
      <Panel density="compact" surface={data || loading ? 'raised' : 'base'}>
        <SectionHeader id="senior-dashboard-operations-heading" title="عملیات و تجربهٔ مشتری" level={2} />
        {data ? <>
          <OnTimeDelivery {...data} />
          <div className="senior-dashboard-support-metrics">
            <div>
              <h3>رضایت مشتری</h3>
              <p><strong><KpiObservation result={data.csat} /></strong> {data.csat.status === 'available' && <span>{data.csatUnit}</span>}</p>
              <span className="senior-dashboard-kpi-context senior-dashboard-csat-context">
                {data.csatTarget !== null && <span>هدف {amount(data.csatTarget.toFixed(2))}</span>}
                {data.responses !== null && <span>{amount(data.responses)} پاسخ</span>}
              </span>
            </div>
            <div>
              <h3>میانهٔ پاسخ اول</h3>
              <p><strong><KpiObservation result={data.responseTime} /></strong> {data.responseTime.status === 'available' && <span>{data.responseUnit}</span>}</p>
              {data.responseTarget !== null && <span className="senior-dashboard-kpi-context">
                هدف <KpiValue value={data.responseTarget} unit={data.responseUnit} />
              </span>}
            </div>
          </div>
        </> : loading ? (
          <>
            <div className="senior-dashboard-delivery" aria-hidden="true">
              <Skeleton title={false} paragraph={{ rows: 2, width: ['48%', '30%'] }} styles={metricSkeleton} />
              <div className="senior-dashboard-delivery-track" />
            </div>
            <div className="senior-dashboard-support-metrics" aria-hidden="true">
              <div><Skeleton title={false} paragraph={{ rows: 2, width: ['80%', '60%'] }} styles={metricSkeleton} /></div>
              <div><Skeleton title={false} paragraph={{ rows: 2, width: ['80%', '60%'] }} styles={metricSkeleton} /></div>
            </div>
          </>
        ) : <p>داده‌ای برای نمایش وجود ندارد.</p>}
      </Panel>
    </section>
  )
}

export function PerformanceSummary({ financial, operational, loading }: {
  financial: FinancialPerformanceData | undefined
  operational: OperationalPerformanceData | undefined
  loading: boolean
}) {
  return (
    <div className="senior-dashboard-performance">
      <FinancialPerformance data={financial} loading={loading} />
      <OperationalPerformance data={operational} loading={loading} />
    </div>
  )
}
