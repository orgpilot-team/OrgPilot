import { ApartmentOutlined, BarChartOutlined, DownOutlined, MessageOutlined, RocketOutlined } from '@ant-design/icons'
import { Skeleton } from 'antd'
import { motion, useReducedMotion } from 'motion/react'
import { Panel, SectionHeader } from '../../../shared/design-system/patterns/Panel'
import type { ScopeEntry } from '../analytics/dashboard-analytics-model'
import './organizational-child-navigation.css'

const icons = { commercial: BarChartOutlined, operations: RocketOutlined, support: MessageOutlined }

export function scopeSectionId(prefix: string, scopeId: string) {
  return `${prefix}-scope-${encodeURIComponent(scopeId)}`
}

export function childTriggerId(prefix: string, scopeId: string) {
  return `${scopeSectionId(prefix, scopeId)}-trigger`
}

export function OrganizationalChildNavigation({ prefix, children, selected, title, level = 3, loading, onSelect }: {
  prefix: string
  children: readonly ScopeEntry[] | undefined
  selected: string | undefined
  title: string
  level?: 2 | 3
  loading?: boolean
  onSelect: (scopeId: string) => void
}) {
  const reducedMotion = useReducedMotion()
  const headingId = `${prefix}-navigation`

  return (
    <section className="dashboard-child-navigation" aria-labelledby={headingId}>
      <Panel density="compact" surface={children?.length || loading ? 'raised' : 'base'}>
        <SectionHeader id={headingId} level={level} title={title} />
        {children?.length ? <div className="dashboard-child-list">
          {children.map((child) => {
            const Icon = child.icon ? icons[child.icon] : ApartmentOutlined
            const expanded = child.id === selected
            return (
              <motion.button
                id={childTriggerId(prefix, child.id)}
                type="button"
                key={child.id}
                className="dashboard-child-trigger"
                aria-expanded={expanded}
                aria-controls={expanded ? scopeSectionId(prefix, child.id) : undefined}
                whileTap={reducedMotion ? undefined : { scale: 0.985 }}
                transition={{ duration: 0.16, ease: 'easeOut' }}
                onClick={() => onSelect(child.id)}
              >
                <span className="dashboard-child-icon" aria-hidden="true"><Icon /></span>
                <span><strong>{child.name}</strong>{child.description && <small>{child.description}</small>}</span>
                <DownOutlined className="dashboard-child-arrow" aria-hidden="true" />
              </motion.button>
            )
          })}
        </div> : loading ? (
          <div className="dashboard-child-list" aria-hidden="true">
            {[0, 1, 2].map((index) => <Skeleton.Button key={index} block />)}
          </div>
        ) : <p>{children ? 'زیرمجموعه‌ای برای مشاهده وجود ندارد.' : 'داده‌ای برای نمایش وجود ندارد.'}</p>}
      </Panel>
    </section>
  )
}
