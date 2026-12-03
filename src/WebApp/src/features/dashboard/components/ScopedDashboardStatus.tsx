import { Button } from 'antd'
import { PanelState } from '../../../shared/design-system/patterns/PanelState'

const statusMessages = {
  unavailable: 'داده‌های داشبورد هنوز در دسترس نیست',
  unauthenticated: 'نشست پایان یافته است. دوباره وارد شوید.',
  forbidden: 'دسترسی به داده‌های داشبورد مجاز نیست',
  conflict: 'نسخهٔ داده‌ها تغییر کرده است',
  error: 'خطا در دریافت داده‌های داشبورد',
}

export function ScopedDashboardStatus({ kind, onRetry }: {
  kind: keyof typeof statusMessages | 'loading'
  onRetry: (() => void) | undefined
}) {
  if (kind === 'loading') return <PanelState kind="loading" title="در حال بارگیری داده‌های داشبورد" />

  const status = kind === 'error' || kind === 'conflict' ? 'error' : 'warning'
  const canRetry = onRetry && kind !== 'unauthenticated' && kind !== 'forbidden'
  return <PanelState kind={status} title={statusMessages[kind]}
    action={canRetry ? <Button onClick={onRetry}>تلاش دوباره</Button> : undefined} />
}
