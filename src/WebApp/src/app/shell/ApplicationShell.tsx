import { MenuFoldOutlined, MenuUnfoldOutlined, MoonOutlined, SunOutlined } from '@ant-design/icons'
import { useId, useState } from 'react'
import { matchPath, Outlet, useLocation, useNavigate } from 'react-router'
import { PrimaryNavigationMenu } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import type { PrimaryNavigationItem } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import { useDidrahTheme } from '../../shared/design-system/theme/DidrahThemeProvider'
import './application-shell.css'

const navigationItems = [
  {
    id: '/',
    label: 'خانه',
    icon: <NavigationIcon path="M2.5 10 12 2.5l9.5 7.5M4.5 8.5v12h5v-6h5v6h5v-12" />,
  },
  {
    id: '/assistant',
    label: 'دستیار هوشمند',
    icon: <NavigationIcon filled path="M10.8 2.1a1.2 1.2 0 0 1 2.4 0c1.1 6 2.6 7.5 8.7 8.7a1.2 1.2 0 0 1 0 2.4c-6.1 1.2-7.6 2.7-8.7 8.7a1.2 1.2 0 0 1-2.4 0c-1.1-6-2.6-7.5-8.7-8.7a1.2 1.2 0 0 1 0-2.4c6.1-1.2 7.6-2.7 8.7-8.7Z" />,
  },
  {
    id: '/dashboard',
    label: 'داشبورد مدیریتی',
    icon: <NavigationIcon path="M4.5 2.5h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2H4.5a2 2 0 0 1-2-2V4.5a2 2 0 0 1 2-2Zm10.6 0h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2h-4.4a2 2 0 0 1-2-2V4.5a2 2 0 0 1 2-2ZM4.5 13.1h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2H4.5a2 2 0 0 1-2-2v-4.4a2 2 0 0 1 2-2Zm10.6 0h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2h-4.4a2 2 0 0 1-2-2v-4.4a2 2 0 0 1 2-2Z" />,
  },
  {
    id: '/workflow-control',
    label: 'اتاق کنترل گردش کار',
    icon: <NavigationIcon path="M9 2.5h6v6H9zM2.5 15.5h6v6h-6zM15.5 15.5h6v6h-6zM12 8.5v3.5M5.5 15.5V12h13v3.5" />,
  },
] satisfies readonly PrimaryNavigationItem[]

function NavigationIcon({ path, filled = false }: { path: string; filled?: boolean }) {
  return (
    <svg viewBox="0 0 24 24" focusable="false">
      <path
        d={path}
        fill={filled ? 'currentColor' : 'none'}
        stroke={filled ? 'none' : 'currentColor'}
        strokeWidth="1.8"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
    </svg>
  )
}

export function ApplicationShell({ visiblePaths }: { visiblePaths: readonly string[] }) {
  const [collapsed, setCollapsed] = useState(false)
  const navigationId = useId()
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const { theme, setTheme } = useDidrahTheme()
  const visibleItems = navigationItems.filter(({ id }) => visiblePaths.includes(id))
  const activeItemId = visibleItems.find(({ id }) => matchPath(id, pathname))?.id ?? null
  const darkMode = theme === 'dark'
  const collapseLabel = collapsed ? 'باز کردن نوار ناوبری' : 'جمع کردن نوار ناوبری'
  const themeAction = darkMode ? 'تغییر به حالت روشن' : 'تغییر به حالت تاریک'

  return (
    <div className="didrah-application-shell">
      <div className="didrah-application-sidebar">
        <div className="didrah-application-navigation" id={navigationId}>
          <PrimaryNavigationMenu
            items={visibleItems}
            activeItemId={activeItemId}
            onNavigate={(path) => {
              if (path !== activeItemId) void navigate(path)
            }}
            collapsed={collapsed}
          />
        </div>
        <div className="didrah-application-sidebar-controls">
          <button
            type="button"
            aria-label={collapseLabel}
            aria-controls={navigationId}
            aria-expanded={!collapsed}
            title={collapseLabel}
            onClick={() => setCollapsed((current) => !current)}
          >
            {collapsed ? <MenuFoldOutlined aria-hidden /> : <MenuUnfoldOutlined aria-hidden />}
          </button>
          <button
            type="button"
            aria-label={themeAction}
            title={themeAction}
            onClick={() => setTheme(darkMode ? 'light' : 'dark')}
          >
            {darkMode ? <SunOutlined aria-hidden /> : <MoonOutlined aria-hidden />}
          </button>
        </div>
      </div>
      <main className="didrah-application-content">
        <Outlet />
      </main>
    </div>
  )
}
