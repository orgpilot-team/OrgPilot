import { Button } from 'antd'
import { ApartmentOutlined } from '@ant-design/icons'
import { Alert } from '../../../shared/design-system/patterns/Alert'
import { PersianDatePicker } from '../../../shared/design-system/patterns/PersianDatePicker'
import { OrganizationalExplorer } from '../OrganizationalExplorer'
import type { ScopedDashboardReader } from '../analytics/scoped-dashboard-api'
import { PerformanceSummary } from './PerformanceSummary'
import { TrendAnalysis } from './TrendAnalysis'
import { AdditionalKpiSection } from '../components/AdditionalKpiSection'
import { fullDate } from '../analytics/dashboard-format'
import type { SeniorDashboardResult } from './senior-dashboard-model'
import './senior-dashboard.css'

const statusMessage = {
  loading: 'در حال بارگیری داده‌های داشبورد',
  unavailable: 'داده‌های داشبورد هنوز در دسترس نیست',
  unauthenticated: 'نشست پایان یافته است. دوباره وارد شوید.',
  forbidden: 'دسترسی به داده‌های داشبورد مجاز نیست',
  error: 'خطا در دریافت داده‌های داشبورد',
}

export function SeniorDashboard({ result, isReading, referenceDates, selectedDate, onReferenceDateChange, authorizationKey,
  beforeArrival, readScope, onAccessLost, onRefresh }: {
  result: SeniorDashboardResult
  isReading: boolean
  referenceDates: readonly string[]
  selectedDate: string | undefined
  onReferenceDateChange: (date: string) => void
  authorizationKey: string | null
  beforeArrival: boolean
  readScope: ScopedDashboardReader | undefined
  onAccessLost: (kind: 'unauthenticated' | 'forbidden') => void
  onRefresh: () => void
}) {
  const data = result.kind === 'available' ? result.data : undefined
  const loading = result.kind === 'loading'
  const missingMetrics = data?.trend.metrics.filter(({ reference }) => reference.status === 'missing-source') ?? []
  return (
    <div className="senior-dashboard" aria-labelledby="senior-dashboard-title">
      <header className="senior-dashboard-header">
        <div>
          <h1 id="senior-dashboard-title">داشبورد مدیریتی</h1>
          <p>
            <ApartmentOutlined aria-hidden="true" /> کل سازمان
            {result.kind === 'available' && result.mocked && <><span aria-hidden="true">·</span><span>دادهٔ آزمایشی توسعه</span></>}
            {(data?.correction || data?.restatementReason) && <><span aria-hidden="true">·</span><span>دادهٔ اصلاح‌شده</span></>}
            <span role="status">{isReading ? data ? 'در حال به‌روزرسانی داده‌ها' : statusMessage.loading : ''}</span>
          </p>
        </div>
        {selectedDate && referenceDates.length > 0 && (
          <PersianDatePicker dates={referenceDates} date={selectedDate} onChange={onReferenceDateChange} />
        )}
      </header>
      {data && missingMetrics.length > 0 && <Alert type="warning" title={
        <>در تاریخ <time dateTime={data.referenceDate}>{fullDate(data.referenceDate)}</time>، دادهٔ منبع برای {missingMetrics.map(({ name }) => name).join('، ')} دریافت نشده است.</>
      } />}
      {data?.restatementReason && <Alert type="info" title="نسخهٔ اصلاح‌شدهٔ تاریخ مرجع" description={data.restatementReason} />}
      {result.kind !== 'available' && result.kind !== 'loading' && <p role="status">{statusMessage[result.kind]}
        {(result.kind === 'error' || result.kind === 'unavailable') && <Button onClick={onRefresh}>تلاش دوباره</Button>}</p>}
      <PerformanceSummary financial={data?.financial} operational={data?.operational} loading={loading} />
      <TrendAnalysis snapshot={data} loading={loading} isReading={isReading} onAccessLost={onAccessLost} />
      <AdditionalKpiSection data={isReading ? undefined : data?.additional} />
      <OrganizationalExplorer key={result.kind === 'forbidden' || result.kind === 'unauthenticated' ? result.kind : authorizationKey}
        scopes={data?.units} rootName="کل سازمان" title="کاوش واحدهای سازمانی" loading={loading}
        snapshot={data} authorizationKey={authorizationKey} beforeArrival={beforeArrival} readScope={readScope}
        onAccessLost={onAccessLost} onRefresh={onRefresh} />
    </div>
  )
}
