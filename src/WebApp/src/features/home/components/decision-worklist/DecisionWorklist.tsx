import { FileTextOutlined } from '@ant-design/icons'
import { Segmented } from 'antd'
import { useId, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { HomeReadNotice } from '../../HomeReadNotice'
import { useHomeRead } from '../../use-home-read'
import { filterDecisions } from '../../senior/home-decisions'
import { DecisionDetailDrawer } from './DecisionDetailDrawer'
import { DecisionItem, decisionStatus } from './DecisionItem'
import type { DecisionListEntry, DecisionStatus, DecisionWorklistEntry } from './DecisionItem'
import './decision-worklist.css'

const summaryStatuses = ['Pending', 'RevisionRequested', 'Confirmed'] as const
type DecisionFilter = 'all' | 'mine' | DecisionStatus
const filters = [
  { value: 'all' as const, label: 'همه' },
  ...([...summaryStatuses, 'Rejected'] as const).map(value => ({ value, label: decisionStatus[value].label })),
]
const formatCount = new Intl.NumberFormat('fa-IR')

export function DecisionWorklist({ decisions = [], state, loadDetails, actions, initialFilter = 'all' }: {
  initialFilter?: DecisionFilter
  decisions?: readonly (DecisionListEntry | DecisionWorklistEntry)[]
  state?: ReactNode
  loadDetails?: (id: string, signal: AbortSignal) => Promise<DecisionWorklistEntry>
  actions?: ReactNode
}) {
  const headingId = useId()
  const [filter, setFilter] = useState<DecisionFilter>(initialFilter)
  const [selected, setSelected] = useState<DecisionListEntry | DecisionWorklistEntry>()
  const [drawerOpen, setDrawerOpen] = useState(false)
  const drawerTrigger = useRef<HTMLElement>(null)
  const counts = { Registered: 0, Pending: 0, RevisionRequested: 0, Confirmed: 0, Rejected: 0 }
  for (const decision of decisions) counts[decision.status]++
  const visible = filterDecisions(decisions, filter)
  const options = counts.Registered ? [filters[0], filters[1], filters[3], {value:'Registered' as const,label:decisionStatus.Registered.label}] : loadDetails ? [filters[0], { value: 'mine' as const, label: 'تصمیم‌های من' }, ...filters.slice(1)] : filters
  const detail = useHomeRead(drawerOpen && loadDetails && selected ? selected.id : null,
    signal => loadDetails!(selected!.id, signal))

  return (
    <section className="hm-decisions" aria-labelledby={headingId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={headingId} level={2} title={<><FileTextOutlined aria-hidden="true" /> کارتابل تصمیم‌ها</>}
          actions={actions} />
        {state ?? <>
          {(decisions.length > 1 || filter !== 'all' && !visible.length || loadDetails) && <><dl className="hm-decisions__summary" aria-label="خلاصهٔ وضعیت تصمیم‌ها">
            {(counts.Registered ? ['Pending','Confirmed','Registered'] as const : summaryStatuses).map(status => {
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
              options={options} value={filter} onChange={setFilter} />
          </div></>}
          {visible.length > 0 ? (
            <>
              <span className="didrah-home__visually-hidden" role="status">
                {options.find(option => option.value === filter)?.label}، {formatCount.format(visible.length)} تصمیم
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
        </>}
      </Panel>
      {selected && <DecisionDetailDrawer decision={detail.kind === 'ready' ? detail.value :
        'impact' in selected ? decisions.find((item): item is DecisionWorklistEntry =>
          item.id === selected.id && 'impact' in item) : undefined} open={drawerOpen} onClose={() => setDrawerOpen(false)}
        state={loadDetails && detail.kind !== 'ready' ? <HomeReadNotice read={detail} /> : undefined}
        onClosed={() => drawerTrigger.current?.focus({ preventScroll: true })} />}
    </section>
  )
}
