import { ApartmentOutlined } from '@ant-design/icons'
import { Alert } from '../../../shared/design-system/patterns/Alert'
import { PersianDatePicker } from '../../../shared/design-system/patterns/PersianDatePicker'
import type { ScopedDashboardRootResult } from '../analytics/scoped-dashboard-model'
import { fullDate } from '../analytics/dashboard-format'
import './scoped-dashboard-header.css'

export function ScopedDashboardHeader({ titleId, scope, date, onDateChange, root }: {
  titleId: string
  scope: { name: string; dates: readonly string[] } | null
  date: string | undefined
  onDateChange: (date: string) => void
  root: Extract<ScopedDashboardRootResult, { kind: 'available' }> | undefined
}) {
  const missingNames = root?.data.metrics.filter(({ reference }) => reference.status === 'missing-source')
    .map(({ name }) => name) ?? []

  return (
    <>
      <header className="scoped-dashboard-header">
        <div>
          <h1 id={titleId}>داشبورد مدیریتی</h1>
          {scope && <p>
            <ApartmentOutlined aria-hidden="true" /> {scope.name}
            {root?.mocked !== false && root && <><span aria-hidden="true">·</span><span>دادهٔ آزمایشی توسعه</span></>}
          </p>}
        </div>
        {scope && date && <PersianDatePicker dates={scope.dates} date={date} onChange={onDateChange} />}
      </header>

      {root && missingNames.length > 0 && <Alert type="warning" title={
        <>در تاریخ <time dateTime={root.snapshot.referenceDate}>{fullDate(root.snapshot.referenceDate)}</time>، دادهٔ منبع برای {missingNames.join('، ')} دریافت نشده است.</>
      } />}
      {root?.snapshot.restatementReason && <Alert type="info" title="نسخهٔ اصلاح‌شدهٔ تاریخ مرجع"
        description={root.snapshot.restatementReason} />}
      {root && root.data.correctedMetricIds.length > 0 && <Alert type="info" title="داده‌های تاریخ مرجع اصلاح شده‌اند"
        description={root.correctionArrivalDate && <>
          تاریخ دریافت داده‌های دیررس <time dateTime={root.correctionArrivalDate}>{fullDate(root.correctionArrivalDate)}</time>
        </>} />}
    </>
  )
}
