import type { ComponentType } from 'react'
import { createBrowserRouter, isRouteErrorResponse, Outlet, useNavigation, useRouteError } from 'react-router'
import type { RouteObject } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { PanelState } from '../shared/design-system/patterns/PanelState'
import { PresentationProvider, usePresentationContext } from '../shared/session/PresentationContext'
import type { PresentationCapability } from '../shared/session/PresentationContext'
import { getMockPresentation } from './presentation-mocks'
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
  const isForbidden = isRouteErrorResponse(error) && error.status === 403

  return (
    <main style={routeViewStyle}>
      {isForbidden ? (
        <ForbiddenState />
      ) : (
        <PanelState kind="error" title="خطا در نمایش صفحه" description="صفحه را دوباره بارگیری کنید." />
      )}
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
    load: async () => (await import('./pages/RouteStates')).AssistantPlaceholder,
  },
  {
    path: '/dashboard',
    capability: 'dashboard',
    load: async () => (await import('./pages/RouteStates')).DashboardPlaceholder,
  },
  {
    path: '/workflow-control',
    capability: 'workflow-control',
    load: async () => (await import('./pages/RouteStates')).WorkflowPlaceholder,
  },
]

function ProductShell() {
  const { capabilities } = usePresentationContext()
  const visiblePaths = productPages.filter(({ capability }) => capabilities.includes(capability)).map(({ path }) => path)

  return <ApplicationShell visiblePaths={visiblePaths} />
}

function createProductRoute({ path, capability, load }: ProductPage): RouteObject {
  const lazy = {
    Component: async () => {
      const Page = await load()

      return function ProtectedPage() {
        const { capabilities } = usePresentationContext()
        return capabilities.includes(capability) ? <Page /> : <ForbiddenState />
      }
    },
  }

  return path === '/' ? { index: true, lazy } : { path, lazy }
}

const productRoute: RouteObject = {
  Component: ProductShell,
  HydrateFallback: RouteLoading,
  ErrorBoundary: RouteErrorBoundary,
  children: productPages.map(createProductRoute),
}

const routes: RouteObject[] = [productRoute]

if (import.meta.env.DEV) {
  routes.push({
    path: 'design-system',
    lazy: { Component: async () => (await import('./design-system-lab/DesignSystemLab')).default },
  })
}

routes.push({
  path: '*',
  lazy: { Component: async () => (await import('./pages/RouteStates')).NotFoundPage },
})

const router = createBrowserRouter([
  {
    Component: RouteLayout,
    HydrateFallback: RouteLoading,
    ErrorBoundary: RouteErrorBoundary,
    children: routes,
  },
])

const presentation = getMockPresentation()

export function AppRouter() {
  return (
    <PresentationProvider value={presentation}>
      <RouterProvider router={router} />
    </PresentationProvider>
  )
}
