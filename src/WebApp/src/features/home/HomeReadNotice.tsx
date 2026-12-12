import { Button } from 'antd'
import { ProductHttpError } from '../../shared/api/product-http'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { accountLoginPath } from '../../shared/session/account-session'

export function HomeReadNotice({ read }: { read: { kind: 'loading' } | { kind: 'error'; error: unknown } }) {
  if (read.kind === 'loading') return <PanelState kind="loading" title="در حال بارگیری اطلاعات" />

  const status = read.error instanceof ProductHttpError ? read.error.status : undefined
  if (status === 401) return <PanelState kind="warning" title="نشست پایان یافته است"
    action={<Button href={accountLoginPath}>ورود</Button>} />
  if (status === 403) return <PanelState kind="warning" title="شما به این اطلاعات دسترسی ندارید" />
  if (status === 404) return <PanelState kind="empty" title="اطلاعات در دسترس نیست" />
  const refresh = <Button onClick={() => window.location.reload()}>بارگیری دوباره</Button>
  if (status === 409) return <PanelState kind="warning" title="نسخهٔ داده تغییر کرده است" action={refresh} />
  return <PanelState kind="error" title="خطا در بارگیری اطلاعات" action={refresh} />
}
