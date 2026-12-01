import { ApartmentOutlined, CalendarOutlined } from '@ant-design/icons'
import { Button, Popover } from 'antd'
import { fullDate, referenceDate } from '../fixtures/senior-dashboard-data'
import { OrganizationalExplorer } from './OrganizationalExplorer'
import { PerformanceSummary } from './PerformanceSummary'
import { TrendAnalysis } from './TrendAnalysis'
import './senior-dashboard.css'

function DashboardHeader() {
  const businessDate = fullDate(referenceDate)

  return (
    <header className="senior-dashboard-header">
      <div>
        <h1 id="senior-dashboard-title">داشبورد مدیریتی</h1>
        <p><ApartmentOutlined aria-hidden="true" /> سازمان آرکا <span aria-hidden="true">·</span> کل سازمان</p>
      </div>
      <Popover
        trigger="click"
        placement="bottomLeft"
        content={<span>در نمونهٔ داده‌های مرجع، فقط همین تاریخ در دسترس است.</span>}
      >
        <Button icon={<CalendarOutlined aria-hidden="true" />}>
          تاریخ مرجع <time dateTime={referenceDate}>{businessDate}</time>
        </Button>
      </Popover>
    </header>
  )
}

export function SeniorDashboard() {
  return (
    <div className="senior-dashboard" aria-labelledby="senior-dashboard-title">
      <DashboardHeader />
      <PerformanceSummary />
      <TrendAnalysis />
      <OrganizationalExplorer />
    </div>
  )
}
