import { DoubleLeftOutlined, DoubleRightOutlined, LogoutOutlined, SettingOutlined } from '@ant-design/icons'
import { Dropdown } from 'antd'
import type { MenuProps } from 'antd'
import { useReducedMotion } from 'motion/react'
import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import type { CSSProperties, KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent } from 'react'
import { matchPath, Outlet, useLocation, useNavigate } from 'react-router'
import { PrimaryNavigationMenu } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import type { PrimaryNavigationItem } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import { ThemeSwitch } from '../../shared/design-system/theme/ThemeSwitch'
import { AssistantPersona } from '../../features/assistant/AssistantPersona'
import type { AssistantActivity, PersonaPosition } from '../../features/assistant/AssistantPersona'
import { PanelState } from '../../shared/design-system/patterns/PanelState'
import { AssistantPanelProvider } from './assistant-panel-context'
import type { AssistantPanelMode } from './assistant-panel-context'
import './application-shell.css'

const AssistantPage = lazy(() => import('../../features/assistant/AssistantPage').then(module => ({ default: module.AssistantPage })))

const navigationItems = [
  {
    id: '/',
    label: 'خانه',
    icon: <NavigationIcon path="M2.5 10 12 2.5l9.5 7.5M4.5 8.5v12h5v-6h5v6h5v-12" />,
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
  {
    id: '/reports',
    label: 'گزارش‌ها',
    icon: <NavigationIcon path="M5 2.5h9l5 5v14H5v-19ZM14 2.5v5h5M8.5 12h7M8.5 16h7" />,
  },
] satisfies readonly PrimaryNavigationItem[]

const managementPath = '/management'
const assistantMinimumContentWidth = 600
const assistantInitialWidth = 400

type AssistantPosition = Readonly<{ left: number; top: number }>
type AssistantDrag = { pointerId: number; startX: number; startY: number; left: number; top: number }
type AssistantResize = { pointerId: number; startX: number; width: number; doubled: boolean }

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

export function ApplicationShell({ visiblePaths, obscured, assistantSuspended, collapsed, onToggleSidebar, onLogout }: {
  visiblePaths: readonly string[]
  obscured: boolean
  assistantSuspended: boolean
  collapsed: boolean
  onToggleSidebar: () => void
  onLogout: () => void
}) {
  const [settingsOpen, setSettingsOpen] = useState(false)
  const settingsTrigger = useRef<HTMLButtonElement>(null)
  const shellRef = useRef<HTMLDivElement>(null)
  const sidebarRef = useRef<HTMLDivElement>(null)
  const assistantPanelRef = useRef<HTMLDivElement>(null)
  const assistantAvatarRef = useRef<HTMLButtonElement>(null)
  const modalFocusReturn = useRef<HTMLElement | null>(null)
  const previousMode = useRef<AssistantPanelMode>('closed')
  const modalRestoreMode = useRef<'docked' | 'floating'>('docked')
  const dragRef = useRef<AssistantDrag | null>(null)
  const resizeRef = useRef<AssistantResize | null>(null)
  const [assistantMode, setAssistantMode] = useState<AssistantPanelMode>('closed')
  const [assistantMounted, setAssistantMounted] = useState(false)
  const [maximized, setMaximized] = useState(false)
  const [assistantWidth, setAssistantWidth] = useState(assistantInitialWidth)
  const [assistantPosition, setAssistantPosition] = useState<AssistantPosition>({ left: 24, top: 96 })
  const [assistantParams, setAssistantParams] = useState(() => new URLSearchParams())
  const [personaPosition, setPersonaPosition] = useState<PersonaPosition>()
  const [assistantActivity, setAssistantActivity] = useState<AssistantActivity>('idle')
  const reducedMotion = useReducedMotion()
  const { pathname } = useLocation()
  const navigate = useNavigate()
  const visibleItems = navigationItems.filter(({ id }) => visiblePaths.includes(id))
  const activeItemId = visibleItems.find(({ id }) => matchPath(id, pathname))?.id ?? null
  const canOpenAssistant = visiblePaths.includes('/assistant')
  const canOpenManagement = visiblePaths.includes(managementPath)
  const managementActive = canOpenManagement && Boolean(matchPath(managementPath, pathname))
  const settingsItems: NonNullable<MenuProps['items']> = []

  if (canOpenManagement) {
    const managementItem = {
      key: managementPath,
      label: 'مرکز مدیریت',
      icon: <SettingOutlined aria-hidden="true" />,
      'aria-current': managementActive ? 'page' : undefined,
    }
    settingsItems.push(managementItem)
  }

  if (visiblePaths.includes('/setup')) {
    settingsItems.push({ key: '/setup', label: 'راه‌اندازی اولیه', icon: <SettingOutlined aria-hidden="true" /> })
  }

  if (visiblePaths.includes('/accounts')) {
    settingsItems.push({ key: '/accounts', label: 'ایجاد حساب مدیران', icon: <SettingOutlined aria-hidden="true" /> })
  }

  if (settingsItems.length > 0) settingsItems.push({ type: 'divider' })

  settingsItems.push({ key: 'logout', label: 'خروج از حساب', icon: <LogoutOutlined aria-hidden="true" /> })

  function assistantSpace() {
    const shell = shellRef.current
    const sidebar = sidebarRef.current
    if (!shell || !sidebar) return window.innerWidth
    const style = window.getComputedStyle(shell)
    const padding = Number.parseFloat(style.paddingLeft) + Number.parseFloat(style.paddingRight)
    const gap = Number.parseFloat(style.columnGap)
    return shell.clientWidth - sidebar.clientWidth - padding - gap * 2
  }

  function canDock(width = assistantWidth) {
    return assistantSpace() - width >= assistantMinimumContentWidth
  }

  function openAssistant(params?: URLSearchParams) {
    if (!canOpenAssistant || assistantSuspended) return
    if (params) {
      if (params.toString() !== assistantParams.toString()) setAssistantActivity('idle')
      setAssistantParams(new URLSearchParams(params))
    }
    setAssistantMounted(true)
    setAssistantMode(mode => mode === 'closed' ? 'docked' : mode)
  }

  function closeAssistant() {
    setAssistantMode('closed')
  }

  function enterModal(restoreMode: 'docked' | 'floating', maximize = false) {
    setMaximized(maximize)
    if (assistantMode !== 'modal') {
      const active = document.activeElement
      modalFocusReturn.current = active instanceof HTMLElement ? active : null
      modalRestoreMode.current = restoreMode
    }
    setSettingsOpen(false)
    setAssistantMode('modal')
  }

  function exitModal(nextMode = modalRestoreMode.current, nextWidth = assistantWidth) {
    const resolved = nextMode === 'docked' && !canDock(nextWidth) ? 'floating' : nextMode
    setAssistantMode(resolved)
    if (resolved === 'floating') {
      const height = Math.min(window.innerHeight * 0.78, 832)
      setAssistantPosition(position => ({
        left: Math.min(Math.max(8, window.innerWidth - nextWidth - 8), Math.max(8, position.left)),
        top: Math.min(Math.max(8, window.innerHeight - height - 8), Math.max(8, position.top)),
      }))
    }
  }

  function togglePin(): boolean {
    const current = assistantMode === 'modal' ? modalRestoreMode.current : assistantMode
    if (current !== 'docked' && current !== 'floating') return false
    const next = current === 'docked' ? 'floating' : 'docked'
    let resolved: 'docked' | 'floating' = next
    if (next === 'docked') {
      const maximumDockWidth = Math.min(window.innerWidth - 32, assistantSpace() - assistantMinimumContentWidth)
      if (maximumDockWidth < 320) {
        if (collapsed) return false
        onToggleSidebar()
        setAssistantWidth(320)
      } else {
        setAssistantWidth(width => Math.min(width, maximumDockWidth))
      }
    }
    if (assistantMode === 'modal') modalRestoreMode.current = resolved
    setAssistantMode(resolved)
    return true
  }

  function toggleMaximize() {
    if (assistantMode === 'modal') exitModal()
    else if (assistantMode === 'docked' || assistantMode === 'floating') enterModal(assistantMode, true)
  }

  function beginAssistantResize(event: ReactPointerEvent<HTMLButtonElement>) {
    if (event.button !== 0 || assistantMode === 'closed') return
    event.preventDefault()
    event.stopPropagation()
    event.currentTarget.setPointerCapture(event.pointerId)
    resizeRef.current = { pointerId: event.pointerId, startX: event.clientX, width: assistantPanelRef.current?.clientWidth ?? assistantWidth,
      doubled: assistantMode === 'modal' }
  }

  function moveAssistantResize(event: ReactPointerEvent<HTMLButtonElement>) {
    const resize = resizeRef.current
    if (!resize || resize.pointerId !== event.pointerId) return
    setMaximized(false)
    const delta = event.clientX - resize.startX
    const width = Math.min(window.innerWidth - 32, Math.max(320, resize.width + delta * (resize.doubled ? 2 : 1)))
    setAssistantWidth(width)
    if (assistantMode === 'floating') {
      setAssistantPosition(position => ({ ...position, left: Math.min(window.innerWidth - width - 8, position.left) }))
    }
    const threshold = assistantSpace() * 0.65
    if (assistantMode !== 'modal' && width >= threshold) {
      const restore = assistantMode === 'docked' ? 'docked' : 'floating'
      enterModal(restore)
    } else if (assistantMode === 'modal' && width < threshold * 0.92) {
      exitModal(modalRestoreMode.current, width)
    }
  }

  function finishAssistantResize(event: ReactPointerEvent<HTMLButtonElement>) {
    if (resizeRef.current?.pointerId === event.pointerId) resizeRef.current = null
  }

  function beginAssistantDrag(event: ReactPointerEvent<HTMLDivElement>) {
    if (assistantMode !== 'floating' || event.button !== 0 || (event.target as HTMLElement).closest('button')) return
    event.preventDefault()
    event.currentTarget.setPointerCapture(event.pointerId)
    const panel = assistantPanelRef.current?.getBoundingClientRect()
    dragRef.current = { pointerId: event.pointerId, startX: event.clientX, startY: event.clientY,
      left: assistantPosition.left, top: panel?.top ?? assistantPosition.top }
  }

  function moveAssistantDrag(event: ReactPointerEvent<HTMLDivElement>) {
    const drag = dragRef.current
    if (!drag || drag.pointerId !== event.pointerId) return
    const panel = assistantPanelRef.current?.getBoundingClientRect()
    const width = panel?.width ?? assistantWidth
    const height = panel?.height ?? window.innerHeight * 0.78
    setAssistantPosition({
      left: Math.min(window.innerWidth - width - 8, Math.max(8, drag.left + event.clientX - drag.startX)),
      top: Math.min(window.innerHeight - height - 8, Math.max(8, drag.top + event.clientY - drag.startY)),
    })
  }

  function finishAssistantDrag(event: ReactPointerEvent<HTMLDivElement>) {
    if (dragRef.current?.pointerId === event.pointerId) dragRef.current = null
  }

  function resizeByKeyboard(event: ReactKeyboardEvent<HTMLButtonElement>) {
    const step = event.shiftKey ? 40 : 16
    if (event.key === 'ArrowRight' || event.key === 'ArrowLeft') {
      event.preventDefault()
      const direction = event.key === 'ArrowRight' ? 1 : -1
      setMaximized(false)
      const currentWidth = assistantPanelRef.current?.clientWidth ?? assistantWidth
      const width = Math.min(window.innerWidth - 32, Math.max(320, currentWidth + direction * step))
      setAssistantWidth(width)
      if (assistantMode === 'floating') {
        setAssistantPosition(position => ({ ...position,
          left: Math.min(window.innerWidth - width - 8, Math.max(8, position.left)) }))
      }
      const threshold = assistantSpace() * 0.65
      if (assistantMode !== 'modal' && width >= threshold) enterModal(assistantMode === 'docked' ? 'docked' : 'floating')
      else if (assistantMode === 'modal' && width < threshold * 0.92) exitModal(modalRestoreMode.current, width)
    } else if (event.key === 'Home') {
      event.preventDefault()
      setAssistantWidth(320)
      if (assistantMode === 'modal') exitModal(modalRestoreMode.current, 320)
    } else if (event.key === 'End') {
      event.preventDefault()
      const width = Math.max(320, assistantSpace() * 0.65)
      setAssistantWidth(width)
      if (assistantMode !== 'modal') enterModal(assistantMode === 'docked' ? 'docked' : 'floating')
    }
  }

  function handleAssistantKeyDown(event: ReactKeyboardEvent<HTMLDivElement>) {
    if (assistantMode !== 'modal') return
    if (event.key === 'Escape') {
      event.preventDefault()
      event.stopPropagation()
      exitModal()
      return
    }
    if (event.key !== 'Tab') return
    const panel = assistantPanelRef.current
    if (!panel) return
    const focusable = [...panel.querySelectorAll<HTMLElement>(
      'a[href], button:not([disabled]), input:not([disabled]), textarea:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])',
    )].filter(element => !element.closest('[hidden], [aria-hidden="true"], [inert]') && element.getClientRects().length > 0)
    const first = focusable[0]
    const last = focusable.at(-1)
    if (!first || !last) return
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault()
      last.focus()
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault()
      first.focus()
    }
  }

  useEffect(() => {
    if (assistantMode === 'docked' && !canDock()) setAssistantMode('floating')
  }, [assistantMode, assistantWidth, collapsed])

  useEffect(() => {
    if (obscured && settingsOpen) setSettingsOpen(false)
  }, [obscured, settingsOpen])

  useEffect(() => {
    const handleResize = () => {
      if (assistantMode === 'docked' && !canDock()) setAssistantMode('floating')
      const bounds = assistantPanelRef.current?.getBoundingClientRect()
      const panelWidth = bounds?.width ?? assistantWidth
      const panelHeight = bounds?.height ?? Math.min(window.innerHeight * 0.78, 832)
      setAssistantPosition(position => ({
        left: Math.min(window.innerWidth - panelWidth - 8, Math.max(8, position.left)),
        top: Math.min(window.innerHeight - panelHeight - 8, Math.max(8, position.top)),
      }))
    }
    window.addEventListener('resize', handleResize)
    return () => window.removeEventListener('resize', handleResize)
  }, [assistantMode, assistantWidth])

  useEffect(() => {
    const previous = previousMode.current
    if (assistantMode === 'modal' && previous !== 'modal') {
      requestAnimationFrame(() => assistantPanelRef.current?.querySelector<HTMLButtonElement>('[aria-label="بستن دستیار"]')?.focus({ preventScroll: true }))
    } else if (assistantMode === 'closed' && previous !== 'closed') {
      assistantAvatarRef.current?.focus({ preventScroll: true })
    } else if (previous === 'modal' && assistantMode !== 'modal') {
      const target = modalFocusReturn.current
      requestAnimationFrame(() => {
        if (target?.isConnected) target.focus({ preventScroll: true })
        else assistantPanelRef.current?.querySelector<HTMLElement>('[data-assistant-maximize]')?.focus({ preventScroll: true })
      })
    } else if (previous === 'closed' && assistantMode !== 'closed') {
      requestAnimationFrame(() => assistantPanelRef.current?.querySelector<HTMLElement>('h1')?.focus({ preventScroll: true }))
    }
    previousMode.current = assistantMode
  }, [assistantMode])

  function closeSettings() {
    setSettingsOpen(false)
    settingsTrigger.current?.focus({ preventScroll: true })
  }

  const assistantStyle = { '--assistant-panel-width': `${assistantWidth}px` } as CSSProperties
  const floatingStyle = assistantMode === 'floating'
    ? { left: assistantPosition.left, top: assistantPosition.top }
    : undefined
  const [preview, showPreview] = useState<import('./assistant-panel-context').AssistantPanelContextValue['preview']>()
  const assistantPanelContext = { openAssistant, preview, showPreview }

  return (
    <AssistantPanelProvider value={assistantPanelContext}>
      <div className="didrah-application-viewport" hidden={obscured} data-assistant-mode={assistantMode}>
        <div ref={shellRef} className="didrah-application-shell" data-assistant-mode={assistantMode}>
          <div ref={sidebarRef} className="didrah-application-sidebar" inert={assistantMode === 'modal' || undefined}>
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
                        if ((key === managementPath || key === '/setup' || key === '/accounts') && key !== pathname)
                          void navigate(String(key))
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
          <main className="didrah-application-content" inert={assistantMode === 'modal' || undefined}>
            <div key={pathname} className="didrah-application-page-scroll didrah-scrollbar didrah-scrollbar--inset"
              tabIndex={0} role="region" aria-label="محتوای صفحه">
              <Outlet />
            </div>
          </main>
          {assistantMounted && canOpenAssistant && (
            <div ref={assistantPanelRef} className="didrah-assistant-shell-panel" data-assistant-mode={assistantMode} data-maximized={maximized}
              role={assistantMode === 'modal' ? 'dialog' : 'region'} aria-label="پنل گفت‌وگوی دستیار"
              aria-modal={assistantMode === 'modal' || undefined} aria-busy={assistantSuspended || undefined}
              tabIndex={assistantMode === 'modal' ? -1 : undefined}
              hidden={assistantMode === 'closed'} style={{ ...assistantStyle, ...floatingStyle }}
              onKeyDown={handleAssistantKeyDown}>
              <Suspense fallback={<PanelState kind="loading" title="دستیار در حال بارگیری است" />}>
                <AssistantPage params={assistantParams} onParamsChange={setAssistantParams} mode={assistantMode}
                  pinned={assistantMode === 'docked' || (assistantMode === 'modal' && modalRestoreMode.current === 'docked')}
                  width={assistantWidth}
                  onClose={closeAssistant} onTogglePin={togglePin} onToggleMaximize={toggleMaximize}
                  onHeaderPointerDown={beginAssistantDrag} onHeaderPointerMove={moveAssistantDrag}
                  onHeaderPointerUp={finishAssistantDrag} onResizePointerDown={beginAssistantResize}
                  onResizePointerMove={moveAssistantResize} onResizePointerUp={finishAssistantResize}
                  onResizeKeyDown={resizeByKeyboard} onActivityChange={setAssistantActivity} />
              </Suspense>
            </div>
          )}
        </div>
        {assistantMode === 'modal' && <div className="didrah-assistant-modal-backdrop" aria-hidden="true" />}
        {canOpenAssistant && assistantMode === 'closed' && (
          <AssistantPersona position={personaPosition} onPositionChange={setPersonaPosition}
            ref={assistantAvatarRef} activity={assistantActivity} disabled={assistantSuspended}
            onOpen={() => openAssistant()} />
        )}
      </div>
    </AssistantPanelProvider>
  )
}
