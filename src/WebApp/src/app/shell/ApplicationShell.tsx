import { DoubleLeftOutlined, DoubleRightOutlined, LogoutOutlined, SettingOutlined } from '@ant-design/icons'
import { Dropdown } from 'antd'
import type { MenuProps } from 'antd'
import { useReducedMotion } from 'motion/react'
import { useRef, useState } from 'react'
import { matchPath, Outlet, useLocation, useNavigate } from 'react-router'
import { PrimaryNavigationMenu } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import type { PrimaryNavigationItem } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import { ThemeSwitch } from '../../shared/design-system/theme/ThemeSwitch'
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
    id: '/reports',
    label: 'گزارش‌ها',
    icon: <NavigationIcon path="M5 2.5h9l5 5v14H5v-19ZM14 2.5v5h5M8.5 12h7M8.5 16h7" />,
  },
  {
    id: '/workflow-control',
    label: 'اتاق کنترل گردش کار',
    icon: <NavigationIcon path="M9 2.5h6v6H9zM2.5 15.5h6v6h-6zM15.5 15.5h6v6h-6zM12 8.5v3.5M5.5 15.5V12h13v3.5" />,
  },
  {
    id: '/setup',
    label: 'راه‌اندازی اولیه',
    icon: <NavigationIcon path="M12 3v18M3 12h18" />,
  },
  {
    id: '/accounts',
    label: 'ایجاد حساب مدیران',
    icon: <NavigationIcon path="M12 3a4 4 0 1 0 0 8 4 4 0 0 0 0-8ZM4 21v-2a7 7 0 0 1 7-7h2M18 14v7M14.5 17.5h7" />,
  },
] satisfies readonly PrimaryNavigationItem[]

const managementPath = '/management'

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

export function ApplicationShell({ visiblePaths, obscured, collapsed, onToggleSidebar, onLogout }: {
  visiblePaths: readonly string[]
  obscured: boolean
  collapsed: boolean
  onToggleSidebar: () => void
  onLogout: () => void
}) {
  const [settingsOpen, setSettingsOpen] = useState(false)
  const settingsTrigger = useRef<HTMLButtonElement>(null)
  const reducedMotion = useReducedMotion()
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const visibleItems = navigationItems.filter(({ id }) => visiblePaths.includes(id))
  const activeItemId = visibleItems.find(({ id }) => matchPath(id, pathname))?.id ?? null
  const canOpenManagement = visiblePaths.includes(managementPath)
  const managementActive = canOpenManagement && Boolean(matchPath(managementPath, pathname))
  const settingsItems: NonNullable<MenuProps['items']> = []

  if (obscured && settingsOpen) setSettingsOpen(false)

  if (canOpenManagement) {
    const managementItem = {
      key: managementPath,
      label: 'مرکز مدیریت',
      icon: <SettingOutlined aria-hidden="true" />,
      'aria-current': managementActive ? 'page' : undefined,
    }
    settingsItems.push(managementItem)
  }

  settingsItems.push({ key: 'logout', label: 'خروج از حساب', icon: <LogoutOutlined aria-hidden="true" /> })

  function closeSettings() {
    setSettingsOpen(false)
    settingsTrigger.current?.focus({ preventScroll: true })
  }

  return (
    <div className="didrah-application-viewport" hidden={obscured}>
      <div className="didrah-application-shell">
        <div className="didrah-application-sidebar">
          <PrimaryNavigationMenu
            items={visibleItems}
            activeItemId={activeItemId}
            collapsed={collapsed}
            onNavigate={(path) => {
              if (path !== activeItemId) void navigate(path)
            }}
            headerContent={<ThemeSwitch className="didrah-application-theme-switch" />}
            footerContent={(
              <div className="didrah-application-sidebar-tools">
                <Dropdown
                  trigger={['click']}
                  placement="topRight"
                  autoFocus
                  transitionName={reducedMotion ? '' : undefined}
                  open={!obscured && settingsOpen}
                  onOpenChange={setSettingsOpen}
                  menu={{
                    'aria-label': 'تنظیمات',
                    items: settingsItems,
                    selectable: false,
                    onKeyDown: (event) => {
                      if (event.key === 'Escape') {
                        event.stopPropagation()
                        closeSettings()
                      }
                    },
                    onClick: ({ key }) => {
                      closeSettings()
                      if (key === managementPath && !managementActive) void navigate(managementPath)
                      if (key === 'logout') onLogout()
                    },
                  }}
                >
                  <button ref={settingsTrigger} type="button" aria-label="تنظیمات" aria-haspopup="menu"
                    aria-expanded={!obscured && settingsOpen} data-current={managementActive || undefined}>
                    <SettingOutlined aria-hidden="true" />
                  </button>
                </Dropdown>
                <button type="button" aria-expanded={!collapsed}
                  aria-label={collapsed ? 'باز کردن نوار کناری' : 'جمع کردن نوار کناری'}
                  onClick={onToggleSidebar}>
                  {collapsed ? <DoubleLeftOutlined aria-hidden="true" /> : <DoubleRightOutlined aria-hidden="true" />}
                </button>
              </div>
            )}
          />
        </div>
        <main className="didrah-application-content">
          <div key={pathname} className="didrah-application-page-scroll didrah-scrollbar didrah-scrollbar--inset"
            tabIndex={0} role="region" aria-label="محتوای صفحه">
            <Outlet />
          </div>
        </main>
      </div>
    </div>
  )
}
