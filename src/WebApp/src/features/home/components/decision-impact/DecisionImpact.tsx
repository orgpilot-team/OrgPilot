import { BarChartOutlined, QuestionCircleOutlined } from '@ant-design/icons'
import { Segmented } from 'antd'
import { useId, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { DecisionImpactDetailDrawer } from './DecisionImpactDetailDrawer'
import { DecisionImpactItem, impactNumber, impactOutcomes } from './DecisionImpactItem'
import type { DecisionImpactEntry } from './DecisionImpactItem'
import './decision-impact.css'

const summaryGroups = [
  { outcome: 'improved', ...impactOutcomes.improved },
  { outcome: 'worsened', ...impactOutcomes.worsened },
  { outcome: 'no_change', ...impactOutcomes.no_change },
  { outcome: 'too_early', icon: impactOutcomes.too_early.icon, label: 'در انتظار سنجش' },
  { outcome: 'unknown', icon: QuestionCircleOutlined, label: 'نامشخص' },
] as const

const filters = [
  { value: 'all', label: 'همه' },
  { value: 'improved', label: 'بهبود' },
  { value: 'worsened', label: 'افت' },
  { value: 'no_change', label: 'بدون تغییر' },
  { value: 'too_early', label: 'در انتظار سنجش' },
  { value: 'unknown', label: 'نامشخص' },
] as const
type ImpactFilter = typeof filters[number]['value']

function matchesOutcome(outcome: DecisionImpactEntry['outcome'], filter: Exclude<ImpactFilter, 'all'>) {
  if (filter === 'unknown') return outcome === 'not_isolatable' || outcome === 'insufficient_data' ||
    outcome === 'assessment_unavailable' || outcome === 'unavailable'
  return filter === 'too_early' ? outcome === 'too_early' || outcome === 'awaiting_measurement' ||
    outcome === 'awaiting_execution' : outcome === filter
}

export function DecisionImpact({ decisions = [], state, loadDetails }: {
  decisions?: readonly DecisionImpactEntry[]
  state?: ReactNode
  loadDetails?: (decision: DecisionImpactEntry, assessmentId: string | undefined, signal: AbortSignal) => Promise<DecisionImpactEntry>
}) {
  const headingId = useId()
  const [filter, setFilter] = useState<ImpactFilter>('all')
  const [selected, setSelected] = useState<DecisionImpactEntry>()
  const [drawerOpen, setDrawerOpen] = useState(false)
  const drawerTrigger = useRef<HTMLElement>(null)

  const visible = filter === 'all' ? decisions : decisions.filter(({ outcome }) => matchesOutcome(outcome, filter))

  return (
    <section className="hm-impact" aria-labelledby={headingId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={headingId} level={2} title={<><BarChartOutlined aria-hidden="true" /> اثربخشی تصمیم‌ها</>} />
        {state ?? <>
          <dl className="hm-impact__summary" aria-label="خلاصهٔ ارزیابی اثربخشی">
            {summaryGroups.map(({ outcome, icon: Icon, label }) => {
              const count = decisions.filter(decision => matchesOutcome(decision.outcome, outcome)).length
              return (
                <div key={outcome} data-outcome={outcome}>
                  <dt><Icon aria-hidden="true" /> {label}</dt>
                  <dd>{impactNumber(count)}</dd>
                </div>
              )
            })}
          </dl>
          <div>
            <Segmented<ImpactFilter> size="small" name={`${headingId}-filter`} aria-label="فیلتر نتایج ارزیابی تصمیم‌ها"
              options={[...filters]} value={filter} onChange={setFilter} />
          </div>
          <span className="didrah-home__visually-hidden" role="status">
            {filters.find(option => option.value === filter)?.label}، {impactNumber(visible.length)} تصمیم
          </span>
          {visible.length > 0 ? (
            <ul className="hm-impact__list" role="list">
              {visible.map(decision => (
                <DecisionImpactItem key={decision.id} decision={decision} onDetails={trigger => {
                  drawerTrigger.current = trigger
                  setSelected(decision)
                  setDrawerOpen(true)
                }} />
              ))}
            </ul>
          ) : <PanelState kind="empty" title="تصمیمی با این نتیجهٔ ارزیابی وجود ندارد" />}
        </>}
      </Panel>
      {selected && <DecisionImpactDetailDrawer key={selected.id} decision={selected} open={drawerOpen} loadDetails={loadDetails}
        onClose={() => setDrawerOpen(false)} onClosed={() => drawerTrigger.current?.focus({ preventScroll: true })} />}
    </section>
  )
}
