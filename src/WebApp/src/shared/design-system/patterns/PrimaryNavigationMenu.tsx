import { Tooltip } from 'antd'
import { useEffect, useId, useState } from 'react'
import type { CSSProperties, ReactNode } from 'react'
import './primary-navigation-menu.css'

export type PrimaryNavigationItem = Readonly<{
  id: string
  label: string
  /** The label gives the button its accessible name. */
  icon: ReactNode
  disabled?: boolean
}>

export type PrimaryNavigationMenuProps = Readonly<{
  items: readonly PrimaryNavigationItem[]
  activeItemId: string | null
  onNavigate: (itemId: string) => void
  collapsed?: boolean
  ariaLabel?: string
}>

function ActiveNavigationDetail() {
  const id = useId()
  const accent = `${id}-accent`
  const curve = `${id}-curve`
  const dot = `${id}-dot`
  const glow = `${id}-glow`
  const dotGlow = `${id}-dot-glow`

  return (
    <svg className="didrah-primary-nav-active-detail" viewBox="0 0 144 72" aria-hidden="true">
      <defs>
        <path id={curve} d="M47.5 0A23 23 0 0 1 70.5 23V49A23 23 0 0 1 47.5 72" />
        <linearGradient className="didrah-primary-nav-accent-ink" id={accent} x1="0" y1="0" x2="0" y2="72" gradientUnits="userSpaceOnUse">
          <stop offset="0" stopOpacity="0" />
          <stop offset=".12" stopOpacity=".08" />
          <stop offset=".20" stopOpacity=".3" />
          <stop offset=".31" stopOpacity=".68" />
          <stop offset=".69" stopOpacity=".68" />
          <stop offset=".80" stopOpacity=".3" />
          <stop offset=".88" stopOpacity=".08" />
          <stop offset="1" stopOpacity="0" />
        </linearGradient>
        <radialGradient id={dot} cx="60%" cy="38%" r="67%">
          <stop stopColor="#6393ff" />
          <stop offset="47%" stopColor="#4979f5" />
          <stop offset="100%" stopColor="#2144b9" />
        </radialGradient>
        <filter id={glow} x="-100%" y="-25%" width="300%" height="150%">
          <feGaussianBlur stdDeviation="1.65" />
        </filter>
        <filter id={dotGlow} x="-60%" y="-60%" width="220%" height="220%">
          <feGaussianBlur stdDeviation="1.45" />
        </filter>
      </defs>
      <path className="didrah-primary-nav-selected-fill" d="M48 0A24 24 0 0 1 72 24V48A24 24 0 0 1 48 72H144V0Z" />
      <use href={`#${curve}`} fill="none" stroke={`url(#${accent})`} strokeWidth="5.5" opacity=".42" filter={`url(#${glow})`} />
      <use href={`#${curve}`} fill="none" stroke={`url(#${accent})`} strokeWidth="2.7" />
      <circle cx="36" cy="36" r="8.6" fill="#1c4bea" opacity=".43" filter={`url(#${dotGlow})`} />
      <circle cx="36" cy="36" r="8" fill={`url(#${dot})`} />
    </svg>
  )
}

export function PrimaryNavigationMenu({
  items, activeItemId, onNavigate, collapsed = false, ariaLabel = 'ناوبری اصلی',
}: PrimaryNavigationMenuProps) {
  const [openTooltipId, setOpenTooltipId] = useState<string | null>(null)
  const activeIndex = items.findIndex((item) => item.id === activeItemId)
  const tooltipOpen = items.some((item) => item.id === openTooltipId)

  useEffect(() => {
    if (!tooltipOpen) {
      setOpenTooltipId(null)
      return
    }

    function dismissTooltip(event: KeyboardEvent) {
      if (event.key === 'Escape' && !event.isComposing) setOpenTooltipId(null)
    }

    document.addEventListener('keydown', dismissTooltip)
    return () => document.removeEventListener('keydown', dismissTooltip)
  }, [tooltipOpen])

  return (
    <nav className="didrah-primary-nav-sidebar" data-collapsed={collapsed ? '' : undefined} dir="rtl" lang="fa" aria-label={ariaLabel}>
      <header className="didrah-primary-nav-header">
        <p className="didrah-primary-nav-brand">دیدراه <span>هوش مصنوعی</span></p>
      </header>

      <div className="didrah-primary-nav-frame">
        <div className="didrah-primary-nav-scroll">
          <div className="didrah-primary-nav-content" style={{ '--primary-nav-active-index': activeIndex } as CSSProperties}>
            {items.length === 0 ? (
              <p className="didrah-primary-nav-empty" role="status">گزینه‌ای برای ناوبری وجود ندارد.</p>
            ) : (
              <ul className="didrah-primary-nav-list" role="list">
                {items.map(({ id, label, icon, disabled }, index) => {
                  const active = index === activeIndex

                  return (
                    <li className="didrah-primary-nav-row" key={id}>
                      {active && <ActiveNavigationDetail />}
                      <Tooltip
                        title={<bdi>{label}</bdi>}
                        placement="left"
                        trigger={['hover', 'focus']}
                        motion={{ motionName: '' }}
                        open={id === openTooltipId}
                        onOpenChange={(open) => {
                          setOpenTooltipId((current) => {
                            if (open) return id
                            return current === id ? null : current
                          })
                        }}
                      >
                        <button
                          className="didrah-primary-nav-select"
                          type="button"
                          aria-current={active ? 'page' : undefined}
                          aria-disabled={disabled || undefined}
                          onClick={disabled ? undefined : () => onNavigate(id)}
                        >
                          <span className="didrah-primary-nav-icon" aria-hidden="true">{icon}</span>
                          <bdi className="didrah-primary-nav-label">{label}</bdi>
                        </button>
                      </Tooltip>
                    </li>
                  )
                })}
              </ul>
            )}
          </div>
        </div>
      </div>
    </nav>
  )
}
