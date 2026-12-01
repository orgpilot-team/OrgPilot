import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { SeniorDashboard } from './senior/SeniorDashboard'

export function DashboardPage() {
  const { role } = usePresentationContext()

  switch (role) {
    case 'senior-manager':
      return <SeniorDashboard />
    case 'unit-manager':
    case 'team-supervisor':
      return (
        <>
          <h1>داشبورد مدیریتی</h1>
          <p>این صفحه موقت است.</p>
        </>
      )
    default:
      return <PanelState kind="warning" title="داشبورد در دسترس نیست" description="نقش مدیریتی مشخص نشده است." />
  }
}
