import { Link } from 'react-router'
import { PanelState } from '../../shared/design-system/patterns/PanelState'

export function WorkflowPlaceholder() {
  return (
    <>
      <h1>اتاق کنترل گردش کار</h1>
      <p>این صفحه موقت است.</p>
    </>
  )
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
