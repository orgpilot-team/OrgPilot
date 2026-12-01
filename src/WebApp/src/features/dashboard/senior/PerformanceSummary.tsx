import { ArrowDownOutlined, AimOutlined } from '@ant-design/icons'
import type { CSSProperties } from 'react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import { amount, snapshot, support, thresholds } from '../fixtures/senior-dashboard-data'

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

function FinancialPerformance() {
  const attainment = thresholds.K_ORG_REV_MTD_ATTAIN
  const actual = Number(snapshot.K_ORG_REV_MTD_ATTAIN)
  const threshold = actual <= attainment.crit ? attainment.crit : attainment.warn
  const status = actual <= attainment.crit ? 'critical' : 'warning'

  return (
    <section className="senior-dashboard-financial" aria-labelledby="senior-dashboard-financial-heading">
      <Panel density="compact" surface="raised">
        <SectionHeader id="senior-dashboard-financial-heading" title="عملکرد مالی و تجاری" level={2} />
        <div className="senior-dashboard-financial-grid">
          <div className="senior-dashboard-financial-values">
            <div>
              <h3>درآمد خالص روزانه</h3>
              <strong className="senior-dashboard-revenue"><bdi dir="ltr">{amount(snapshot.K_ORG_NET_REV)}</bdi></strong>
              <span className="senior-dashboard-kpi-context">میلیون تومان</span>
            </div>
            <div>
              <h3>تعداد سفارش‌ها</h3>
              <strong><bdi dir="ltr">{amount(snapshot.K_ORG_ORDERS)}</bdi></strong>
              <span className="senior-dashboard-kpi-context">خط مبنا {amount(support.orderBaseline)} سفارش</span>
            </div>
          </div>
          <div className="senior-dashboard-financial-target">
            <AttainmentRing value={snapshot.K_ORG_REV_MTD_ATTAIN} target={attainment.target} />
            {actual <= threshold && (
              <span className="senior-dashboard-threshold" data-status={status}>
                <ArrowDownOutlined aria-hidden="true" /> {actual === threshold ? 'در آستانهٔ' : 'کمتر از آستانهٔ'}{' '}
                <bdi dir="ltr">{amount(threshold)}٪</bdi>
              </span>
            )}
          </div>
        </div>
      </Panel>
    </section>
  )
}

function OnTimeDelivery({ value, target }: { value: string; target: number }) {
  const trackStyle = { '--actual': value + '%', '--target': target + '%' } as CSSProperties
  const { crit, warn } = thresholds.K_ORG_ONTIME
  const actual = Number(value)
  const status = actual <= crit ? 'critical' : actual <= warn ? 'warning' : 'normal'

  return (
    <div className="senior-dashboard-delivery" data-status={status}>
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
        {amount(support.onTime)} از {amount(support.delivered)} تحویل به‌موقع
      </span>
    </div>
  )
}

function OperationalPerformance() {
  return (
    <section className="senior-dashboard-operations" aria-labelledby="senior-dashboard-operations-heading">
      <Panel density="compact" surface="raised">
        <SectionHeader id="senior-dashboard-operations-heading" title="عملیات و تجربهٔ مشتری" level={2} />
        <OnTimeDelivery value={snapshot.K_ORG_ONTIME} target={thresholds.K_ORG_ONTIME.target} />
        <div className="senior-dashboard-support-metrics">
          <div>
            <h3>رضایت مشتری</h3>
            <p><strong><bdi dir="ltr">{amount(snapshot.K_ORG_CSAT)}</bdi></strong> <span>از ۵</span></p>
            <span className="senior-dashboard-kpi-context senior-dashboard-csat-context">
              <span>هدف {amount(thresholds.K_ORG_CSAT.target.toFixed(2))}</span>
              <span>{amount(support.responses)} پاسخ</span>
            </span>
          </div>
          <div>
            <h3>میانهٔ پاسخ اول</h3>
            <p><strong><bdi dir="ltr">{amount(snapshot.K_ORG_FRT_MED)}</bdi></strong> <span>ساعت</span></p>
            <span className="senior-dashboard-kpi-context">هدف {amount(thresholds.K_ORG_FRT_MED.target)} ساعت</span>
          </div>
        </div>
      </Panel>
    </section>
  )
}

export function PerformanceSummary() {
  return (
    <div className="senior-dashboard-performance">
      <FinancialPerformance />
      <OperationalPerformance />
    </div>
  )
}
