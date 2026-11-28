import { Link } from 'react-router'
import { PanelState } from '../../shared/design-system/patterns/PanelState'

function RoutePlaceholder({ title }: { title: string }) {
  return (
    <>
      <h1>{title}</h1>
      <p>این صفحه موقت است.</p>
    </>
  )
}

export function HomePlaceholder() {
  return <RoutePlaceholder title="خانه" />
}

export function AssistantPlaceholder() {
  return <RoutePlaceholder title="دستیار هوشمند" />
}

export function DashboardPlaceholder() {
  return <RoutePlaceholder title="داشبورد مدیریتی" />
}

export function WorkflowPlaceholder() {
  return <RoutePlaceholder title="اتاق کنترل گردش کار" />
}

export function NotFoundPage() {
  return (
    <main style={{ padding: 'var(--didrah-space-panel)' }}>
      <h1>صفحه پیدا نشد</h1>
      <PanelState
        kind="empty"
        title="صفحه‌ای در این نشانی وجود ندارد."
        action={<Link to="/" style={{ color: 'inherit' }}>بازگشت به خانه</Link>}
      />
    </main>
  )
}
