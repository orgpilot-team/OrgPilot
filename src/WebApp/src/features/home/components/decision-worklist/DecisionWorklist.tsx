import { FileTextOutlined } from '@ant-design/icons'
import { Segmented } from 'antd'
import { useId, useRef, useState } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { DecisionDetailDrawer } from './DecisionDetailDrawer'
import { DecisionItem, decisionStatus } from './DecisionItem'
import type { DecisionStatus, DecisionWorklistEntry } from './DecisionItem'
import './decision-worklist.css'

const summaryStatuses = ['Pending', 'RevisionRequested', 'Confirmed'] as const
type DecisionFilter = 'all' | DecisionStatus
const filters = [
  { value: 'all' as const, label: 'همه' },
  ...([...summaryStatuses, 'Rejected'] as const).map(value => ({ value, label: decisionStatus[value].label })),
]
const formatCount = new Intl.NumberFormat('fa-IR')

export function DecisionWorklist({ decisions }: { decisions: readonly DecisionWorklistEntry[] }) {
  const headingId = useId()
  const [filter, setFilter] = useState<DecisionFilter>('all')
  const [selected, setSelected] = useState<DecisionWorklistEntry>()
  const [drawerOpen, setDrawerOpen] = useState(false)
  const drawerTrigger = useRef<HTMLElement>(null)
  const counts = { Pending: 0, RevisionRequested: 0, Confirmed: 0, Rejected: 0 }
  for (const decision of decisions) counts[decision.status]++
  const visible = filter === 'all' ? decisions : decisions.filter(decision => decision.status === filter)

  return (
    <section className="hm-decisions" aria-labelledby={headingId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={headingId} level={2} title={<><FileTextOutlined aria-hidden="true" /> کارتابل تصمیم‌ها</>} />
        <dl className="hm-decisions__summary" aria-label="خلاصهٔ وضعیت تصمیم‌ها">
          {summaryStatuses.map(status => {
            const { label, icon: Icon } = decisionStatus[status]
            return (
              <div key={status}>
                <dt><Icon aria-hidden="true" /> {label}</dt>
                <dd>{formatCount.format(counts[status])}</dd>
              </div>
            )
          })}
        </dl>
        <div>
          <Segmented<DecisionFilter> size="small" name={`${headingId}-filter`} aria-label="فیلتر وضعیت تصمیم‌ها"
            options={filters} value={filter} onChange={setFilter} />
        </div>
        {visible.length > 0 ? (
          <>
            <span className="didrah-home__visually-hidden" role="status">
              {filter === 'all' ? 'همه' : decisionStatus[filter].label}، {formatCount.format(visible.length)} تصمیم
            </span>
            <ul className="hm-decisions__list" role="list">
              {visible.map(decision => (
                <DecisionItem key={decision.id} decision={decision} onDetails={trigger => {
                  drawerTrigger.current = trigger
                  setSelected(decision)
                  setDrawerOpen(true)
                }} />
              ))}
            </ul>
          </>
        ) : <PanelState kind="empty" title="تصمیمی در این وضعیت وجود ندارد" />}
      </Panel>
      {selected && <DecisionDetailDrawer decision={selected} open={drawerOpen} onClose={() => setDrawerOpen(false)}
        onClosed={() => drawerTrigger.current?.focus({ preventScroll: true })} />}
    </section>
  )
}
