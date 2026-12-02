import { ApartmentOutlined, CalendarOutlined } from '@ant-design/icons'
import { Button, Popover } from 'antd'
import { OrganizationalExplorer } from './OrganizationalExplorer'
import { PerformanceSummary } from './PerformanceSummary'
import { TrendAnalysis } from './TrendAnalysis'
import { fullDate } from './senior-dashboard-model'
import type { SeniorDashboardResult } from './senior-dashboard-model'
import './senior-dashboard.css'

const statusMessage = {
  loading: 'در حال بارگیری داده‌های داشبورد',
  unavailable: 'داده‌های داشبورد هنوز در دسترس نیست',
  forbidden: 'دسترسی به داده‌های داشبورد مجاز نیست',
  error: 'خطا در دریافت داده‌های داشبورد',
}

export function SeniorDashboard({ result }: { result: SeniorDashboardResult }) {
  const data = result.kind === 'available' ? result.data : undefined
  return (
    <div className="senior-dashboard" aria-labelledby="senior-dashboard-title">
      <header className="senior-dashboard-header">
        <div>
          <h1 id="senior-dashboard-title">داشبورد مدیریتی</h1>
          <p>
            <ApartmentOutlined aria-hidden="true" /> کل سازمان
            {result.kind === 'available' && result.mocked && <><span aria-hidden="true">·</span><span>دادهٔ آزمایشی توسعه</span></>}
          </p>
        </div>
        {data && (
          <Popover trigger="click" placement="bottomLeft" content={<span>{data.dateNotice}</span>}>
            <Button icon={<CalendarOutlined aria-hidden="true" />}>
              تاریخ مرجع <time dateTime={data.referenceDate}>{fullDate(data.referenceDate)}</time>
            </Button>
          </Popover>
        )}
      </header>
      {result.kind !== 'available' && <p role="status">{statusMessage[result.kind]}</p>}
      <PerformanceSummary financial={data?.financial} operational={data?.operational} />
      <TrendAnalysis data={data?.trend} referenceDate={data?.referenceDate} />
      <OrganizationalExplorer units={data?.units} />
    </div>
  )
}
