import { createBrowserRouter, isRouteErrorResponse, Outlet, useNavigation, useRouteError } from 'react-router'
import type { RouteObject } from 'react-router'
import { RouterProvider } from 'react-router/dom'
import { PanelState } from '../shared/design-system/patterns/PanelState'

const routeViewStyle = { padding: 'var(--didrah-space-panel)' }

// Keep the loading and error views available while route modules load.
function RouteLoading() {
  return (
    <div style={routeViewStyle}>
      <PanelState kind="loading" title="در حال بارگیری صفحه" />
    </div>
  )
}

function RouteErrorBoundary() {
  const error = useRouteError()
  const isForbidden = isRouteErrorResponse(error) && error.status === 403

  return (
    <main style={routeViewStyle}>
      {isForbidden ? (
        <PanelState kind="warning" title="دسترسی ممنوع" description="شما به این صفحه دسترسی ندارید." />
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

function ProductLayout() {
  return (
    <main style={routeViewStyle}>
      <Outlet />
    </main>
  )
}

const productRoute: RouteObject = {
  Component: ProductLayout,
  HydrateFallback: RouteLoading,
  ErrorBoundary: RouteErrorBoundary,
  children: [
    {
      index: true,
      lazy: { Component: async () => (await import('./pages/RouteStates')).HomePlaceholder },
    },
    {
      path: 'assistant',
      lazy: { Component: async () => (await import('./pages/RouteStates')).AssistantPlaceholder },
    },
    {
      path: 'dashboard',
      lazy: { Component: async () => (await import('./pages/RouteStates')).DashboardPlaceholder },
    },
    {
      path: 'workflow-control',
      lazy: { Component: async () => (await import('./pages/RouteStates')).WorkflowPlaceholder },
    },
  ],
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

export function AppRouter() {
  return <RouterProvider router={router} />
}
