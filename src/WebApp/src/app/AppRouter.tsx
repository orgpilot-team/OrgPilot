import { Button } from 'antd'
import { useEffect, useEffectEvent, useRef, useState } from 'react'
import type { ComponentType } from 'react'
import { flushSync } from 'react-dom'
import { createBrowserRouter, isRouteErrorResponse, useLoaderData, useLocation, useMatch, useNavigate,
  useRevalidator, useRouteError, useSearchParams } from 'react-router'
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
import { SessionRecoveryPage } from './pages/SessionRecoveryPage'
import { ApplicationShell } from './shell/ApplicationShell'
import { useAssistantPanel } from './shell/assistant-panel-context'
import { watchProductSessionLifecycle } from './product-session-lifecycle'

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

function AssistantCompatibilityRoute() {
  const location = useLocation()
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const { openAssistant } = useAssistantPanel()
  const redirected = useRef(false)

  useEffect(() => {
    if (redirected.current) return
    redirected.current = true
    const conversationParams = new URLSearchParams()
    for (const key of ['conversation', 'measure', 'snapshot', 'scope', 'document']) {
      const value = searchParams.get(key)
      if (value) conversationParams.set(key, value)
    }
    openAssistant(conversationParams)
    const returnTo = (location.state as { returnTo?: unknown } | null)?.returnTo
    const destination = typeof returnTo === 'string' && returnTo.startsWith('/') && !returnTo.startsWith('//') &&
      !returnTo.startsWith('/assistant') ? returnTo : '/'
    void navigate(destination, { replace: true })
  }, [location.state, navigate, openAssistant, searchParams])

  return <PanelState kind="loading" title="دستیار در حال باز شدن است" />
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
    load: async () => AssistantCompatibilityRoute,
  },
  {
    path: '/dashboard',
    capability: 'dashboard',
    load: async () => (await import('../features/dashboard/DashboardPage')).DashboardPage,
  },
  {
    path: '/reports',
    capability: 'dashboard',
    load: async () => (await import('../features/reports/ReportsPage')).ReportsPage,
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

type ProductSessionResult = AccountSessionResult & { readId: number; configurationAccess?: boolean; setupAccess?: boolean }
let sessionReadId = 0

async function loadProductSession({ request }: LoaderFunctionArgs): Promise<ProductSessionResult> {
  const readId = ++sessionReadId
  const result = await fetchAccountSession(request.signal)
  if (result.kind !== 'authenticated') return { ...result, readId }
  const [configurationAccess, setupAccess] = await Promise.all([
    result.session.managerId ? productRequest<void>('GetConfigurationAccess', productUrl('configuration-access'),
      request.signal).then(() => true, () => false) : false,
    result.session.canManageAccounts ? readFirstInstallAccess(request.signal).then(value => value !== null, () => false) : false,
  ])
  request.signal.throwIfAborted()
  return { ...result, readId, configurationAccess, setupAccess }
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

  return redirecting ? (
    <main style={routeViewStyle}>
      <PanelState kind="loading" title="در حال انتقال به صفحه ورود" />
    </main>
  ) : (
    <SessionRecoveryPage kind="access" title="ورود تکمیل نشد"
      description="برای ادامه، فرایند ورود را دوباره شروع کنید." loginPath={accountLoginPath} />
  )
}

function ProductShell() {
  const result = useLoaderData<ProductSessionResult>()
  const workflowRoute = useMatch('/workflow-control')
  const dashboardRoute = useMatch('/dashboard')
  const reportsRoute = useMatch('/reports')
  const { revalidate, state } = useRevalidator()
  const retryInProgress = useRef(false)
  const logoutForm = useRef<HTMLFormElement>(null)
  const [sidebarCollapsed, setSidebarCollapsed] = useState(false)
  const [historySession, setHistorySession] = useState<ProductSessionResult | null>(null)
  const [resumeAfterRead, setResumeAfterRead] = useState<number | null>(null)
  const [suspended, setSuspended] = useState(() => document.visibilityState !== 'visible')
  const authenticated = result.kind === 'authenticated'
  const awaitingResume = resumeAfterRead !== null && result.readId <= resumeAfterRead
  const watchSession = authenticated || awaitingResume
  const hasCachedPage = Boolean(workflowRoute || reportsRoute ||
    (dashboardRoute && authenticated && result.session.dashboard?.managedScopeType === 'organization'))
  if (historySession && historySession !== result) setHistorySession(null)
  if (resumeAfterRead !== null && !awaitingResume) setResumeAfterRead(null)

  const suspendSession = useEffectEvent((persisted: boolean) => {
    flushSync(() => {
      setSuspended(true)
      if (hasCachedPage && persisted) setHistorySession(result)
    })
  })
  const resumeSessionCheck = useEffectEvent(() => {
    // A result from before the return can still be waiting for React to render it.
    const lastStartedRead = sessionReadId
    flushSync(() => {
      setSuspended(false)
      setResumeAfterRead(lastStartedRead)
    })
  })
  const startSessionWatch = useEffectEvent(() => {
    // Losing window focus keeps the page readable; only a hidden page suspends reads.
    const background = document.visibilityState !== 'visible'
    setSuspended(background)
    return watchProductSessionLifecycle(window, document, {
      suspend: suspendSession,
      resume: resumeSessionCheck,
      revalidate,
    }, background)
  })

  useEffect(() => {
    if (!watchSession) return

    try {
      clearAutomaticLogin(window.sessionStorage)
    } catch {
      // The session remains valid even when browser storage is unavailable.
    }

    return startSessionWatch()
  }, [watchSession])

  async function retrySession() {
    if (retryInProgress.current || state === 'loading') return
    retryInProgress.current = true
    try {
      await revalidate()
    } finally {
      retryInProgress.current = false
    }
  }

  if (historySession === result || (awaitingResume && !authenticated)) return <RouteLoading />

  if (result.kind === 'unauthenticated') {
    return state === 'loading' ? <RouteLoading /> : <SignInRedirect />
  }

  if (result.kind !== 'authenticated') {
    const message = sessionRecoveryMessages[result.kind]

    return (
      <SessionRecoveryPage {...message} onRetry={() => void retrySession()} retrying={state === 'loading'} />
    )
  }

  const { managerId, canManageAccounts, antiforgeryToken, dashboard, pageAccess } = result.session
  const allowedPages = productPages.filter(({ capability }) => capability === 'accounts' ? canManageAccounts && result.setupAccess !== true
    : capability === 'setup' ? result.setupAccess === true
    : capability === 'management' ? result.configurationAccess === true || Boolean(managerId && dashboard && pageAccess === 'authorized')
      : result.session.capabilities.includes(capability))
  const capabilities = [...new Set(allowedPages.map(({ capability }) => capability))]
  const visiblePaths = allowedPages.map(({ path }) => path)
  const accessKey = dashboardAccessKey(result.session)
  const readSuspended = suspended || awaitingResume
  const obscured = hasCachedPage && readSuspended
  const scopeKey = JSON.stringify([managerId, canManageAccounts, dashboard?.managedScopeType,
    dashboard?.scopeId, dashboard?.organizationVersion, dashboard?.policyVersion, dashboard?.snapshotId,
    dashboard?.visibleScopes, capabilities, accessKey])
  return (
    <PresentationProvider key={scopeKey} value={{ managedScopeType: dashboard?.managedScopeType ?? null, pageAccess, capabilities,
      dashboardAccessKey: accessKey, dashboardScopeId: dashboard?.scopeId ?? null,
      readSuspended, accountSession: { managerId, dashboard } }}>
      {obscured && <RouteLoading />}
      <form ref={logoutForm} method="post" action={accountLogoutPath} hidden>
        <input type="hidden" name="__RequestVerificationToken" value={antiforgeryToken} />
      </form>
      <ApplicationShell visiblePaths={visiblePaths} obscured={obscured} assistantSuspended={readSuspended} collapsed={sidebarCollapsed}
        onToggleSidebar={() => setSidebarCollapsed((previous) => !previous)}
        onLogout={() => logoutForm.current?.requestSubmit()} />
    </PresentationProvider>
  )
}

const sessionRecoveryMessages = {
  forbidden: { kind: 'access', title: 'دسترسی ممنوع', description: 'این حساب به برنامه دسترسی ندارد.' },
  invalid: { kind: 'connection', title: 'پاسخ نشست معتبر نیست' },
  unavailable: { kind: 'connection', title: 'سرویس ورود در دسترس نیست', description: 'کمی بعد دوباره تلاش کنید.' },
} as const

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
      if (path === '/dashboard' && managedScopeType === null) return <MissingDashboardContext />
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
