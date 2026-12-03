import { Button } from 'antd'
import { useEffect, useState } from 'react'
import type { ComponentType } from 'react'
import { createBrowserRouter, isRouteErrorResponse, Outlet, useLoaderData, useNavigation, useRevalidator, useRouteError } from 'react-router'
import type { LoaderFunctionArgs, RouteObject } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { PanelState } from '../shared/design-system/patterns/PanelState'
import { accountLoginPath, accountLogoutPath, dashboardAccessKey, fetchAccountSession } from '../shared/session/account-session'
import type { AccountSessionResult } from '../shared/session/account-session'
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

function RouteLayout() {
  const navigation = useNavigation()

  return (
    <>
      {navigation.state !== 'idle' ? <RouteLoading /> : null}
      <Outlet />
    </>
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
    path: '/workflow-control',
    capability: 'workflow-control',
    load: async () => (await import('./pages/RouteStates')).WorkflowPlaceholder,
  },
]

function loadProductSession({ request }: LoaderFunctionArgs) {
  return fetchAccountSession(request.signal)
}

function MissingDashboardContext() {
  return <PanelState kind="warning" title="داشبورد در دسترس نیست" description="اطلاعات حوزهٔ مدیریت در نشست موجود نیست." />
}

function ProductShell() {
  const result = useLoaderData<AccountSessionResult>()
  const { revalidate, state } = useRevalidator()
  const [hasAuthenticated, setHasAuthenticated] = useState(false)
  const authenticated = result.kind === 'authenticated'
  if (authenticated && !hasAuthenticated) setHasAuthenticated(true)

  useEffect(() => {
    if (!authenticated) return

    function refreshSession() {
      if (document.visibilityState === 'visible') void revalidate()
    }

    const timer = window.setInterval(refreshSession, 30_000)
    window.addEventListener('focus', refreshSession)
    window.addEventListener('pageshow', refreshSession)
    document.addEventListener('visibilitychange', refreshSession)
    return () => {
      window.clearInterval(timer)
      window.removeEventListener('focus', refreshSession)
      window.removeEventListener('pageshow', refreshSession)
      document.removeEventListener('visibilitychange', refreshSession)
    }
  }, [authenticated, revalidate])

  if (result.kind !== 'authenticated') {
    if (state === 'loading') return <RouteLoading />

    const unauthenticated = result.kind === 'unauthenticated'
    const forbidden = result.kind === 'forbidden'
    const errorTitle = result.kind === 'invalid' ? 'پاسخ نشست معتبر نیست' : 'سرویس ورود در دسترس نیست'
    const loginTitle = hasAuthenticated ? 'نشست پایان یافته است' : 'ورود به دیدراه'

    return (
      <main style={routeViewStyle}>
        {unauthenticated ? (
          <>
            <PanelState kind="empty" title={loginTitle} />
            <Button type="primary" href={accountLoginPath}>ورود</Button>
          </>
        ) : (
          <>
            {forbidden ? <ForbiddenState /> : <PanelState kind="error" title={errorTitle} />}
            <Button onClick={() => void revalidate()}>تلاش دوباره</Button>
          </>
        )}
      </main>
    )
  }

  const { managerId, canManageAccounts, antiforgeryToken, dashboard, pageAccess } = result.session
  const allowedPages = productPages.filter(({ capability }) => result.session.capabilities.includes(capability))
  const capabilities = allowedPages.map(({ capability }) => capability)
  const visiblePaths = allowedPages.map(({ path }) => path)
  const accessKey = dashboardAccessKey(result.session)
  const scopeKey = JSON.stringify([managerId, canManageAccounts, dashboard?.managedScopeType,
    dashboard?.scopeId, dashboard?.organizationVersion, dashboard?.policyVersion, dashboard?.snapshotId,
    dashboard?.visibleScopes, capabilities, accessKey])
  const logout = (
    <form method="post" action={accountLogoutPath}>
      <input type="hidden" name="__RequestVerificationToken" value={antiforgeryToken} />
      <Button htmlType="submit">خروج از حساب</Button>
    </form>
  )

  return (
    <PresentationProvider value={{ managedScopeType: dashboard?.managedScopeType ?? null, pageAccess, capabilities,
      dashboardAccessKey: accessKey, dashboardScopeId: dashboard?.scopeId ?? null }}>
      <ApplicationShell key={scopeKey} visiblePaths={visiblePaths} actions={logout} />
    </PresentationProvider>
  )
}

function createProductRoute({ path, capability, load }: ProductPage): RouteObject {
  // Use a route-level lazy function so import failures reach the error boundary.
  const lazy = async () => {
    const Page = await load()

    function ProtectedPage() {
      const { capabilities, managedScopeType, pageAccess } = usePresentationContext()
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
    Component: RouteLayout,
    HydrateFallback: RouteLoading,
    ErrorBoundary: AppRouteErrorBoundary,
    children: routes,
  },
])

export function AppRouter() {
  return <RouterProvider router={router} />
}
