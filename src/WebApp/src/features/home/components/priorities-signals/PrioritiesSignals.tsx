import { BellOutlined, ClockCircleOutlined, ExclamationCircleOutlined, InboxOutlined, RiseOutlined } from '@ant-design/icons'
import { Segmented } from 'antd'
import { useId, useState } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import './priorities-signals.css'

const lifecycles = ['new', 'ongoing', 'escalated'] as const
type SignalLifecycle = typeof lifecycles[number]
type SignalFilter = 'all' | SignalLifecycle

export type SignalItemData = {
  id: string
  title: string
  scope: string
  explanation: string
  value: number
  unit: string
  lifecycle: SignalLifecycle
  severity: 'warning' | 'critical'
}

const lifecycleLabels = { new: 'جدید', ongoing: 'حل‌نشده', escalated: 'تشدیدشده' } satisfies Record<SignalLifecycle, string>
const lifecycleIcons = { new: InboxOutlined, ongoing: ClockCircleOutlined, escalated: RiseOutlined }
const severityLabels = { warning: 'هشدار', critical: 'بحرانی' }
const filterOptions = [
  { value: 'all' as const, label: 'همه' },
  ...lifecycles.map(value => ({ value, label: lifecycleLabels[value] })),
]
const formatValue = new Intl.NumberFormat('fa-IR')

function SignalSeparator() {
  const gradient = useId()

  return (
    <svg className="priorities-signals__separator" viewBox="0 0 200 2" preserveAspectRatio="none"
      aria-hidden="true" focusable="false">
      <defs>
        <linearGradient id={gradient} x1="0%" x2="100%" y1="0%" y2="0%">
          <stop stopColor="currentColor" stopOpacity="0" />
          <stop stopColor="currentColor" stopOpacity=".58" offset=".5" />
          <stop stopColor="currentColor" stopOpacity="0" offset="1" />
        </linearGradient>
      </defs>
      <path d="M0 1 Q100 -1 200 1 Q100 3 0 1Z" fill={`url(#${gradient})`} />
    </svg>
  )
}

function SignalItem({ signal, separated }: { signal: SignalItemData; separated: boolean }) {
  return (
    <li data-lifecycle={signal.lifecycle}>
      {separated && <SignalSeparator />}
      <div className="priorities-signals__row">
        <span className="priorities-signals__severity" role="img" aria-label={severityLabels[signal.severity]}
          data-severity={signal.severity}>
          <ExclamationCircleOutlined aria-hidden="true" />
        </span>
        <div>
          <div className="priorities-signals__identity">
            <h3>{signal.title}</h3>
            <span>{signal.scope}</span>
          </div>
          <div className="priorities-signals__detail">
            <p>{signal.explanation}</p>
            <div className="priorities-signals__reading">
              <span className="priorities-signals__value"><bdi>{formatValue.format(signal.value)}</bdi> {signal.unit}</span>
              <span className="priorities-signals__lifecycle">{lifecycleLabels[signal.lifecycle]}</span>
            </div>
          </div>
        </div>
      </div>
    </li>
  )
}

export function PrioritiesSignals({ signals }: { signals: readonly SignalItemData[] }) {
  const headingId = useId()
  const [filter, setFilter] = useState<SignalFilter>('all')
  const counts = { new: 0, ongoing: 0, escalated: 0 }
  for (const signal of signals) counts[signal.lifecycle]++
  const visibleSignals = filter === 'all' ? signals : signals.filter(signal => signal.lifecycle === filter)

  return (
    <section className="priorities-signals" aria-labelledby={headingId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={headingId} level={2} title={(
          <><BellOutlined aria-hidden="true" /> اولویت‌ها و سیگنال‌ها</>
        )} />
        <dl className="priorities-signals__summary" aria-label="خلاصهٔ وضعیت سیگنال‌ها">
          {lifecycles.map(lifecycle => {
            const Icon = lifecycleIcons[lifecycle]
            return (
              <div className="priorities-signals__summary-card" key={lifecycle}>
                <dt><Icon aria-hidden="true" /> {lifecycleLabels[lifecycle]}</dt>
                <dd>{formatValue.format(counts[lifecycle])}</dd>
              </div>
            )
          })}
        </dl>
        <div>
          <Segmented<SignalFilter> size="small" name={`${headingId}-filter`} aria-label="فیلتر وضعیت سیگنال‌ها"
            options={filterOptions} value={filter} onChange={setFilter} />
        </div>
        {visibleSignals.length > 0 ? (
          <>
            <span className="didrah-home__visually-hidden" role="status">
              {filter === 'all' ? 'همه' : lifecycleLabels[filter]}، {formatValue.format(visibleSignals.length)} سیگنال
            </span>
            <ul className="priorities-signals__list" role="list">
              {visibleSignals.map((signal, index) => <SignalItem key={signal.id} signal={signal} separated={index > 0} />)}
            </ul>
          </>
        ) : (
          <PanelState kind="empty" title="سیگنالی در این وضعیت وجود ندارد" />
        )}
      </Panel>
    </section>
  )
}
