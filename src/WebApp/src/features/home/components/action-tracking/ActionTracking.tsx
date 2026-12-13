import { UnorderedListOutlined } from '@ant-design/icons'
import { Segmented } from 'antd'
import { useId, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { ActionDetailDrawer } from './ActionDetailDrawer'
import { ActionItem, actionStatuses, overdueStatus } from './ActionItem'
import type { ActionTrackingEntry } from './ActionItem'
import './action-tracking.css'

const summaryStatuses = { ...actionStatuses, Overdue: overdueStatus }
const summaryGroups = ['Scheduled', 'InProgress', 'Executed', 'Overdue'] as const
type ActionGroup = typeof summaryGroups[number]
type ActionFilter = 'all' | ActionGroup

const filters = [
  { value: 'all' as const, label: 'همه' },
  ...summaryGroups.map(value => ({ value, label: summaryStatuses[value].label })),
]
const formatCount = new Intl.NumberFormat('fa-IR')

function inGroup(action: ActionTrackingEntry, group: ActionGroup) {
  return group === 'Overdue' ? action.overdue : action.status === group
}

export function ActionTracking({ actions = [], state }: { actions?: readonly ActionTrackingEntry[]; state?: ReactNode }) {
  const headingId = useId()
  const [filter, setFilter] = useState<ActionFilter>('all')
  const [selected, setSelected] = useState<ActionTrackingEntry>()
  const [drawerOpen, setDrawerOpen] = useState(false)
  const drawerTrigger = useRef<HTMLElement>(null)
  const visible = filter === 'all' ? actions : actions.filter(action => inGroup(action, filter))

  return (
    <section className="hm-actions" aria-labelledby={headingId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={headingId} level={2} title={<><UnorderedListOutlined aria-hidden="true" /> اقدامات و پیگیری‌ها</>} />
        {state ?? <>
          <dl className="hm-actions__summary" aria-label="خلاصهٔ وضعیت اقدامات">
            {summaryGroups.map(group => {
              const { label, icon: Icon } = summaryStatuses[group]
              const count = actions.filter(action => inGroup(action, group)).length
              return (
                <div key={group} data-status={group}>
                  <dt><Icon aria-hidden="true" /> {label}</dt>
                  <dd>{formatCount.format(count)}</dd>
                </div>
              )
            })}
          </dl>
          <div>
            <Segmented<ActionFilter> size="small" name={`${headingId}-filter`} aria-label="فیلتر وضعیت اقدامات"
              options={filters} value={filter} onChange={setFilter} />
          </div>
          <span className="didrah-home__visually-hidden" role="status">
            {filter === 'all' ? 'همه' : summaryStatuses[filter].label}، {formatCount.format(visible.length)} اقدام
          </span>
          {visible.length > 0 ? (
            <ul className="hm-actions__list" role="list">
              {visible.map(action => (
                <ActionItem key={action.id} action={action} onDetails={trigger => {
                  drawerTrigger.current = trigger
                  setSelected(action)
                  setDrawerOpen(true)
                }} />
              ))}
            </ul>
          ) : <PanelState kind="empty" title="اقدامی در این وضعیت وجود ندارد" />}
        </>}
      </Panel>
      {selected && <ActionDetailDrawer action={selected} open={drawerOpen} onClose={() => setDrawerOpen(false)}
        onClosed={() => drawerTrigger.current?.focus({ preventScroll: true })} />}
    </section>
  )
}
