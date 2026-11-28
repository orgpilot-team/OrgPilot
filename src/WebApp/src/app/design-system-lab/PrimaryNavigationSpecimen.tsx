import { useRef, useState } from 'react'
import { NavigationHistorySidebar } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import type { NavigationHistoryGroup } from '../../shared/design-system/patterns/NavigationHistorySidebar'
import { SectionHeader } from '../../shared/design-system/patterns/Panel'
import { PrimaryNavigationMenu } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import type { PrimaryNavigationItem } from '../../shared/design-system/patterns/PrimaryNavigationMenu'
import './primary-navigation-specimen.css'

const iconPaths = {
  home: 'M2.5 10 12 2.5l9.5 7.5M4.5 8.5v12h5v-6h5v6h5v-12',
  workflow: 'M9 2.5h6v6H9zM2.5 15.5h6v6h-6zM15.5 15.5h6v6h-6zM12 8.5v3.5M5.5 15.5V12h13v3.5',
  overview: 'M4.5 2.5h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2H4.5a2 2 0 0 1-2-2V4.5a2 2 0 0 1 2-2Zm10.6 0h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2h-4.4a2 2 0 0 1-2-2V4.5a2 2 0 0 1 2-2ZM4.5 13.1h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2H4.5a2 2 0 0 1-2-2v-4.4a2 2 0 0 1 2-2Zm10.6 0h4.4a2 2 0 0 1 2 2v4.4a2 2 0 0 1-2 2h-4.4a2 2 0 0 1-2-2v-4.4a2 2 0 0 1 2-2Z',
  assistant: 'M10.8 2.1a1.2 1.2 0 0 1 2.4 0c1.1 6 2.6 7.5 8.7 8.7a1.2 1.2 0 0 1 0 2.4c-6.1 1.2-7.6 2.7-8.7 8.7a1.2 1.2 0 0 1-2.4 0c-1.1-6-2.6-7.5-8.7-8.7a1.2 1.2 0 0 1 0-2.4c6.1-1.2 7.6-2.7 8.7-8.7Z',
} as const

function NavigationIcon({ name }: { name: keyof typeof iconPaths }) {
  const filled = name === 'assistant'

  return (
    <svg viewBox="0 0 24 24" focusable="false">
      <path
        d={iconPaths[name]}
        fill={filled ? 'currentColor' : 'none'}
        stroke={filled ? 'none' : 'currentColor'}
        strokeWidth="1.8"
        strokeLinecap="round"
        strokeLinejoin="round"
      />
    </svg>
  )
}

const navigationItems = [
  { id: 'home', label: 'خانه', icon: <NavigationIcon name="home" /> },
  { id: 'assistant', label: 'دستیار هوشمند', icon: <NavigationIcon name="assistant" /> },
  { id: 'dashboard', label: 'داشبورد مدیریتی', icon: <NavigationIcon name="overview" /> },
  { id: 'workflow', label: 'اتاق کنترل گردش کار', icon: <NavigationIcon name="workflow" /> },
] satisfies readonly PrimaryNavigationItem[]

const referenceGroups = [
  { id: 'today', label: 'امروز', items: [{ id: 'annual-sales', title: 'فروش سالانه' }] },
  { id: 'yesterday', label: 'دیروز', items: [
    { id: 'weekly-target', title: 'هدف فروش هفته' },
    { id: 'branch-comparison', title: 'مقایسهٔ فروش شعب' },
    { id: 'stock-shortage', title: 'کمبود موجودی' },
  ] },
] satisfies readonly NavigationHistoryGroup[]

function HistoryReference() {
  const [groups, setGroups] = useState<readonly NavigationHistoryGroup[]>(referenceGroups)
  const [activeItemId, setActiveItemId] = useState<string | null>('annual-sales')
  const [showSettings, setShowSettings] = useState(false)
  const draftCount = useRef(0)

  function newChat() {
    draftCount.current += 1
    const item = {
      id: `draft-${draftCount.current}`,
      title: `گفت‌وگوی تازهٔ ${draftCount.current.toLocaleString('fa-IR')}`,
    }
    setGroups((current) => current.map((group) => group.id === 'today' ? { ...group, items: [item, ...group.items] } : group))
    setActiveItemId(item.id)
  }

  function deleteChat(itemId: string) {
    setGroups((current) => current.map((group) => ({
      ...group,
      items: group.items.filter((item) => item.id !== itemId),
    })))
    setActiveItemId((current) => current === itemId ? null : current)
  }

  return (
    <>
      <NavigationHistorySidebar
        groups={groups}
        activeItemId={activeItemId}
        onSelect={setActiveItemId}
        onDelete={deleteChat}
        onNewChat={newChat}
        onSettings={() => setShowSettings((value) => !value)}
      />
      {showSettings && (
        <div className="lab-theme-control">
          <button type="button" onClick={() => {
            setGroups(referenceGroups)
            setActiveItemId('annual-sales')
          }}>بازنشانی تاریخچهٔ نمونه</button>
        </div>
      )}
    </>
  )
}

export function PrimaryNavigationSpecimen() {
  const [activeItemId, setActiveItemId] = useState('assistant')

  return (
    <section className="lab-primary-navigation" aria-labelledby="lab-primary-navigation-heading">
      <SectionHeader id="lab-primary-navigation-heading" title="منوی ناوبری اصلی" />
      <div className="lab-primary-navigation-stage">
        <div className="lab-primary-navigation-preview">
          <h4>حالت باز</h4>
          <PrimaryNavigationMenu
            items={navigationItems}
            activeItemId={activeItemId}
            onNavigate={setActiveItemId}
            ariaLabel="ناوبری اصلی در حالت باز"
          />
        </div>
        <div className="lab-primary-navigation-preview">
          <h4>حالت جمع‌شده</h4>
          <PrimaryNavigationMenu
            items={navigationItems}
            activeItemId={activeItemId}
            onNavigate={setActiveItemId}
            collapsed
            ariaLabel="ناوبری اصلی در حالت جمع‌شده"
          />
        </div>
        <div className="lab-primary-navigation-preview">
          <h4>مرجع تاریخچهٔ گفت‌وگوها</h4>
          <HistoryReference />
        </div>
      </div>
    </section>
  )
}
