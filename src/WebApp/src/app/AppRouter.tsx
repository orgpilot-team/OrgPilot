import { LogoutOutlined } from '@ant-design/icons'
import { Button } from 'antd'
import { useEffect, useRef, useState } from 'react'
import type { ComponentType } from 'react'
import { flushSync } from 'react-dom'
import { createBrowserRouter, isRouteErrorResponse, useLoaderData, useMatch, useRevalidator, useRouteError } from 'react-router'
import type { LoaderFunctionArgs, RouteObject } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { PanelState } from '../shared/design-system/patterns/PanelState'
import { productRequest, productUrl } from '../shared/api/product-http'
import { readFirstInstallAccess } from '../features/setup/first-install-api'
import { accountLoginPath, accountLogoutPath, dashboardAccessKey, fetchAccountSession } from '../shared/session/account-session'
import type { AccountSessionResult } from '../shared/session/account-session'
import { beginAutomaticLogin, clearAutomaticLogin } from '../shared/session/login-redirect'
import { PresentationProvider, usePresentationContext } from '../shared/session/PresentationContext'
import type { PresentationCapability } from '../shared/session/PresentationContext'
import { ApplicationShell } from './shell/ApplicationShell'

const routeViewStyle = { padding: 'var(--didrah-space-panel)' }

// Keep the loading and error views available while route modules load.
function RouteLoading() {
  return (
    <div style={routeViewStyle}>
      <PanelState kind="loading" title="در حال بارگیری صفحه" />
    </div>
  )
}

function ForbiddenState() {
  return <PanelState kind="warning" title="دسترسی ممنوع" description="شما به این صفحه دسترسی ندارید." />
}

function RouteErrorBoundary() {
  const error = useRouteError()

  if (isRouteErrorResponse(error) && error.status === 403) return <ForbiddenState />

  return (
    <>
      <PanelState kind="error" title="خطا در نمایش صفحه" description="برای تلاش دوباره، صفحه را بارگیری کنید." />
      <Button style={{ marginBlockStart: 'var(--didrah-space-compact)' }} onClick={() => window.location.reload()}>
        بارگیری دوباره
      </Button>
    </>
  )
}

function AppRouteErrorBoundary() {
  return (
    <main style={routeViewStyle}>
      <RouteErrorBoundary />
    </main>
  )
}

type ProductPage = {
  path: `/${string}`
  capability: PresentationCapability
  load: () => Promise<ComponentType>
}

const productPages: readonly ProductPage[] = [
  {
    path: '/',
    capability: 'home',
    load: async () => (await import('../features/home/HomePage')).HomePage,
  },
  {
    path: '/assistant',
    capability: 'assistant',
    load: async () => (await import('../features/assistant/AssistantPage')).AssistantPage,
  },
  {
    path: '/dashboard',
    capability: 'dashboard',
    load: async () => (await import('../features/dashboard/DashboardPage')).DashboardPage,
  },
  {
    path: '/management',
    capability: 'management',
    load: async () => (await import('../features/management/ManagementPage')).ManagementPage,
  },
  {
    path: '/setup',
    capability: 'setup',
    load: async () => (await import('../features/setup/SetupPage')).SetupPage,
  },
  {
    path: '/accounts',
    capability: 'accounts',
    load: async () => (await import('../features/setup/AccountProvisioningPage')).AccountProvisioningPage,
  },
  {
    path: '/workflow-control',
    capability: 'workflow-control',
    load: async () => (await import('../features/workflow-control/WorkflowControlPage')).WorkflowControlPage,
  },
]

type ProductSessionResult = AccountSessionResult & { configurationAccess?: boolean; setupAccess?: boolean }
async function loadProductSession({ request }: LoaderFunctionArgs): Promise<ProductSessionResult> {
  const result = await fetchAccountSession(request.signal)
  if (result.kind !== 'authenticated') return result
  const [configurationAccess, setupAccess] = await Promise.all([
    result.session.managerId ? productRequest<void>('GetConfigurationAccess', productUrl('configuration-access'),
      request.signal).then(() => true, () => false) : false,
    result.session.canManageAccounts ? readFirstInstallAccess(request.signal).then(value => value !== null, () => false) : false,
  ])
  request.signal.throwIfAborted()
  return { ...result, configurationAccess, setupAccess }
}

function MissingDashboardContext() {
  return <PanelState kind="warning" title="داشبورد در دسترس نیست" description="اطلاعات حوزهٔ مدیریت در نشست موجود نیست." />
}

function SignInRedirect() {
  const attempted = useRef(false)
  const [redirecting, setRedirecting] = useState(true)

  useEffect(() => {
    if (attempted.current) return
    attempted.current = true

    try {
      if (beginAutomaticLogin(window.sessionStorage)) {
        window.location.replace(accountLoginPath)
        return
      }
    } catch {
      // If storage or navigation is unavailable, offer an explicit retry.
    }
    setRedirecting(false)
  }, [])

  return redirecting ? <PanelState kind="loading" title="در حال انتقال به صفحه ورود" /> : (
    <>
      <PanelState kind="warning" title="ورود تکمیل نشد" description="برای شروع دوباره فرایند ورود تلاش کنید." />
      <Button type="primary" href={accountLoginPath}>تلاش دوباره</Button>
    </>
  )
}

function ProductShell() {
  const result = useLoaderData<ProductSessionResult>()
  const workflowRoute = useMatch('/workflow-control')
  const dashboardRoute = useMatch('/dashboard')
  const { revalidate, state } = useRevalidator()
  const [historySession, setHistorySession] = useState<ProductSessionResult | null>(null)
  const [focusSession, setFocusSession] = useState<ProductSessionResult | null>(null)
  const [blurred, setBlurred] = useState(false)
  const authenticated = result.kind === 'authenticated'
  const hasCachedPage = Boolean(workflowRoute ||
    (dashboardRoute && authenticated && result.session.dashboard?.managedScopeType === 'organization'))
  if (historySession && historySession !== result) setHistorySession(null)
  if (focusSession && focusSession !== result) setFocusSession(null)

  useEffect(() => {
    if (!authenticated) return

    try {
      clearAutomaticLogin(window.sessionStorage)
    } catch {
      // The session remains valid even when browser storage is unavailable.
    }

    function refreshSession() {
      if (document.visibilityState === 'visible') void revalidate()
    }

    const timer = window.setInterval(refreshSession, 30_000)
    document.addEventListener('visibilitychange', refreshSession)
    return () => {
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', refreshSession)
    }
  }, [authenticated, revalidate])

  useEffect(() => {
    if (!authenticated) return
    function pageHide(event: PageTransitionEvent) {
      if (!hasCachedPage || !event.persisted) return
      flushSync(() => setHistorySession(result))
    }
    function pageShow(event: PageTransitionEvent) {
      if (event.persisted || document.visibilityState === 'visible') void revalidate()
    }
    function regainFocus() {
      if (document.visibilityState !== 'visible') return
      flushSync(() => {
        setBlurred(false)
        if (hasCachedPage) setFocusSession(result)
      })
      void revalidate()
    }
    function loseFocus() {
      if (hasCachedPage) flushSync(() => setBlurred(true))
    }
    window.addEventListener('focus', regainFocus)
    window.addEventListener('blur', loseFocus)
    window.addEventListener('pagehide', pageHide)
    window.addEventListener('pageshow', pageShow)
    return () => {
      window.removeEventListener('focus', regainFocus)
      window.removeEventListener('blur', loseFocus)
      window.removeEventListener('pagehide', pageHide)
      window.removeEventListener('pageshow', pageShow)
    }
  }, [authenticated, hasCachedPage, result, revalidate])

  if (historySession === result) return <RouteLoading />

  if (result.kind !== 'authenticated') {
    if (state === 'loading') return <RouteLoading />

    const unauthenticated = result.kind === 'unauthenticated'
    const forbidden = result.kind === 'forbidden'
    const errorTitle = result.kind === 'invalid' ? 'پاسخ نشست معتبر نیست' : 'سرویس ورود در دسترس نیست'

    return (
      <main style={routeViewStyle}>
        {unauthenticated ? (
          <SignInRedirect />
        ) : (
          <>
            {forbidden ? <ForbiddenState /> : <PanelState kind="error" title={errorTitle} />}
            <Button onClick={() => void revalidate()}>تلاش دوباره</Button>
          </>
        )}
      </main>
    )
  }

  const { managerId, displayName, canManageAccounts, antiforgeryToken, dashboard, pageAccess } = result.session
  const allowedPages = productPages.filter(({ capability }) => capability === 'accounts' ? canManageAccounts && result.setupAccess !== true
    : capability === 'setup' ? result.setupAccess === true
    : capability === 'management' ? result.configurationAccess === true || Boolean(managerId && dashboard && pageAccess === 'authorized')
      : result.session.capabilities.includes(capability))
  const capabilities = allowedPages.map(({ capability }) => capability)
  const visiblePaths = allowedPages.map(({ path }) => path)
  const accessKey = dashboardAccessKey(result.session)
  const obscured = hasCachedPage && (blurred || focusSession === result)
  const scopeKey = JSON.stringify([managerId, canManageAccounts, dashboard?.managedScopeType,
    dashboard?.scopeId, dashboard?.organizationVersion, dashboard?.policyVersion, dashboard?.snapshotId,
    dashboard?.visibleScopes, capabilities, accessKey])
  const logout = (
    <form method="post" action={accountLogoutPath}>
      <input type="hidden" name="__RequestVerificationToken" value={antiforgeryToken} />
      <Button htmlType="submit" icon={<LogoutOutlined aria-hidden="true" />}>خروج از حساب</Button>
    </form>
  )

  return (
    <PresentationProvider key={scopeKey} value={{ managedScopeType: dashboard?.managedScopeType ?? null, pageAccess, capabilities,
      dashboardAccessKey: accessKey, dashboardScopeId: dashboard?.scopeId ?? null, accountSession: { managerId, dashboard } }}>
      {obscured && <RouteLoading />}
      <ApplicationShell visiblePaths={visiblePaths} displayName={displayName} sidebarActions={logout} obscured={obscured} />
    </PresentationProvider>
  )
}

function createProductRoute({ path, capability, load }: ProductPage): RouteObject {
  // Use a route-level lazy function so import failures reach the error boundary.
  const lazy = async () => {
    const Page = await load()

    function ProtectedPage() {
      const { capabilities, managedScopeType, pageAccess } = usePresentationContext()
      if (capability === 'management' || capability === 'setup' || capability === 'accounts')
        return capabilities.includes(capability) ? <Page /> : <ForbiddenState />
      if (pageAccess === 'unavailable') {
        return <PanelState kind="warning" title="اطلاعات دسترسی در دسترس نیست"
          description="در حال حاضر دسترسی به صفحات قابل بررسی نیست." />
      }
      if (!capabilities.includes(capability)) return <ForbiddenState />
      if (capability === 'dashboard' && managedScopeType === null) return <MissingDashboardContext />
      return <Page />
    }

    return { Component: ProtectedPage }
  }

  const route = { lazy, HydrateFallback: RouteLoading, ErrorBoundary: RouteErrorBoundary }
  return path === '/' ? { ...route, index: true } : { ...route, path }
}

const productRoute: RouteObject = {
  loader: loadProductSession,
  shouldRevalidate: () => true,
  HydrateFallback: RouteLoading,
  Component: ProductShell,
  children: productPages.map(createProductRoute),
}

const routes: RouteObject[] = [productRoute]

if (import.meta.env.DEV) {
  routes.push({
    path: 'design-system',
    lazy: async () => ({ Component: (await import('./design-system-lab/DesignSystemLab')).default }),
  })
}

routes.push({
  path: '*',
  lazy: async () => ({ Component: (await import('./pages/RouteStates')).NotFoundPage }),
})

const router = createBrowserRouter([
  {
    HydrateFallback: RouteLoading,
    ErrorBoundary: AppRouteErrorBoundary,
    children: routes,
  },
])

export function AppRouter() {
  return <RouterProvider router={router} />
}
