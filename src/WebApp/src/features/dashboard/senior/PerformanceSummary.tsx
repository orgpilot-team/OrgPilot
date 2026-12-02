import { ArrowDownOutlined, AimOutlined } from '@ant-design/icons'
import type { CSSProperties } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { amount } from './senior-dashboard-model'
import type { FinancialPerformanceData, OperationalPerformanceData } from './senior-dashboard-model'

function AttainmentRing({ value, target }: { value: string; target: number }) {
  const actual = Number(value)
  const upper = Math.max(target, Math.ceil(actual / 25) * 25)
  const ringStyle = {
    '--ring-sweep': (actual / upper * 360) + 'deg',
    '--ring-target': (target / upper * 360) + 'deg',
  } as CSSProperties

  return (
    <div className="senior-dashboard-attainment">
      <div className="senior-dashboard-ring" data-expanded={upper > target || undefined} style={ringStyle}>
        <span className="senior-dashboard-ring-track" aria-hidden="true" />
        <span className="senior-dashboard-ring-fill" aria-hidden="true" />
        {upper > target && <span className="senior-dashboard-ring-target" aria-hidden="true" />}
        <div className="senior-dashboard-ring-label">
          <strong><bdi dir="ltr">{amount(value)}٪</bdi></strong>
          <span>تحقق هدف درآمد ماه</span>
        </div>
      </div>
      <div className="senior-dashboard-ring-caption">
        <span><AimOutlined aria-hidden="true" /> هدف <bdi dir="ltr">{amount(target)}٪</bdi></span>
        {upper > target && <span>مقیاس تا <bdi dir="ltr">{amount(upper)}٪</bdi></span>}
      </div>
    </div>
  )
}

function FinancialPerformance({ data }: { data: FinancialPerformanceData | undefined }) {
  return (
    <section className="senior-dashboard-financial" aria-labelledby="senior-dashboard-financial-heading">
      <Panel density="compact" surface={data ? 'raised' : 'base'}>
        <SectionHeader id="senior-dashboard-financial-heading" title="عملکرد مالی و تجاری" level={2} />
        {data ? <div className="senior-dashboard-financial-grid">
          <div className="senior-dashboard-financial-values">
            <div>
              <h3>درآمد خالص روزانه</h3>
              <strong className="senior-dashboard-revenue"><bdi dir="ltr">{amount(data.revenue)}</bdi></strong>
              <span className="senior-dashboard-kpi-context">میلیون تومان</span>
            </div>
            <div>
              <h3>تعداد سفارش‌ها</h3>
              <strong><bdi dir="ltr">{amount(data.orders)}</bdi></strong>
              <span className="senior-dashboard-kpi-context">خط مبنا {amount(data.orderBaseline)} سفارش</span>
            </div>
          </div>
          <div className="senior-dashboard-financial-target">
            <AttainmentRing value={data.attainment} target={data.attainmentTarget} />
            {data.threshold && (
              <span className="senior-dashboard-threshold" data-status={data.threshold.status}>
                <ArrowDownOutlined aria-hidden="true" /> {data.threshold.atThreshold ? 'در آستانهٔ' : 'کمتر از آستانهٔ'}{' '}
                <bdi dir="ltr">{amount(data.threshold.value)}٪</bdi>
              </span>
            )}
          </div>
        </div> : <p>داده‌ای برای نمایش وجود ندارد.</p>}
      </Panel>
    </section>
  )
}

function OnTimeDelivery({ delivery: value, deliveryTarget: target, deliveryStatus, onTime, delivered }: Pick<
  OperationalPerformanceData, 'delivery' | 'deliveryTarget' | 'deliveryStatus' | 'onTime' | 'delivered'
>) {
  const trackStyle = { '--actual': value + '%', '--target': target + '%' } as CSSProperties

  return (
    <div className="senior-dashboard-delivery" data-status={deliveryStatus}>
      <h3>تحویل به‌موقع</h3>
      <div className="senior-dashboard-delivery-values">
        <strong><bdi dir="ltr">{amount(value)}٪</bdi></strong>
        <span>هدف <bdi dir="ltr">{amount(target)}٪</bdi></span>
      </div>
      <div className="senior-dashboard-delivery-track" style={trackStyle} dir="ltr" aria-hidden="true">
        <span className="senior-dashboard-delivery-fill" />
        <span className="senior-dashboard-delivery-marker" />
      </div>
      <span className="senior-dashboard-kpi-context">
        {amount(onTime)} از {amount(delivered)} تحویل به‌موقع
      </span>
    </div>
  )
}

function OperationalPerformance({ data }: { data: OperationalPerformanceData | undefined }) {
  return (
    <section className="senior-dashboard-operations" aria-labelledby="senior-dashboard-operations-heading">
      <Panel density="compact" surface={data ? 'raised' : 'base'}>
        <SectionHeader id="senior-dashboard-operations-heading" title="عملیات و تجربهٔ مشتری" level={2} />
        {data ? <>
          <OnTimeDelivery {...data} />
          <div className="senior-dashboard-support-metrics">
            <div>
              <h3>رضایت مشتری</h3>
              <p><strong><bdi dir="ltr">{amount(data.csat)}</bdi></strong> <span>از ۵</span></p>
              <span className="senior-dashboard-kpi-context senior-dashboard-csat-context">
                <span>هدف {amount(data.csatTarget.toFixed(2))}</span>
                <span>{amount(data.responses)} پاسخ</span>
              </span>
            </div>
            <div>
              <h3>میانهٔ پاسخ اول</h3>
              <p><strong><bdi dir="ltr">{amount(data.responseTime)}</bdi></strong> <span>ساعت</span></p>
              <span className="senior-dashboard-kpi-context">هدف {amount(data.responseTarget)} ساعت</span>
            </div>
          </div>
        </> : <p>داده‌ای برای نمایش وجود ندارد.</p>}
      </Panel>
    </section>
  )
}

export function PerformanceSummary({ financial, operational }: {
  financial: FinancialPerformanceData | undefined
  operational: OperationalPerformanceData | undefined
}) {
  return (
    <div className="senior-dashboard-performance">
      <FinancialPerformance data={financial} />
      <OperationalPerformance data={operational} />
    </div>
  )
}
