import { BellOutlined, ClockCircleOutlined, ExclamationCircleOutlined, InboxOutlined, RiseOutlined } from '@ant-design/icons'
import { Segmented } from 'antd'
import { useId, useState } from 'react'
import type { ReactNode } from 'react'
import { Panel, SectionHeader } from '../../../../shared/design-system/patterns/Panel'
import { PanelState } from '../../../../shared/design-system/patterns/PanelState'
import { fullDate } from '../../../../shared/design-system/patterns/reference-date-format'
import { formatHomeNumber } from '../../home-format'
import './priorities-signals.css'

const lifecycles = ['new', 'ongoing', 'escalated'] as const
type SignalLifecycle = typeof lifecycles[number]
type SignalFilter = 'all' | SignalLifecycle

type SignalReading = {
  value: number | string | null
  unit: string | null
}

export type SignalItemData = SignalReading & {
  id: string
  title: string | null
  scope: string | null
  explanation: string | null
  lifecycle: SignalLifecycle
  severity: 'warning' | 'critical'
  owner?: string | null
  priority?: number | string | null
  observedOn?: string | null
  members?: readonly (SignalReading & {
    id: string; title: string | null; scope: string; owner: string; suppressed: boolean; observedOn: string | null
  })[]
}

const lifecycleLabels = { new: 'جدید', ongoing: 'حل‌نشده', escalated: 'تشدیدشده' } satisfies Record<SignalLifecycle, string>
const lifecycleIcons = { new: InboxOutlined, ongoing: ClockCircleOutlined, escalated: RiseOutlined }
const severityLabels = { warning: 'هشدار', critical: 'بحرانی' }
const filterOptions = [
  { value: 'all' as const, label: 'همه' },
  ...lifecycles.map(value => ({ value, label: lifecycleLabels[value] })),
]
const formatValue = new Intl.NumberFormat('fa-IR')
const unavailable = 'در دسترس نیست'

function Reading({ value, unit }: SignalReading) {
  return value === null ? unavailable : <><bdi>{formatHomeNumber(value)}</bdi> {unit ?? 'واحد نامشخص'}</>
}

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
  const grouped = Boolean(signal.members && signal.members.length > 1)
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
            <h3>{signal.title ?? (grouped ? 'گروه سیگنال‌ها' : <bdi>{signal.id}</bdi>)}</h3>
            <span>{signal.scope ?? unavailable}</span>
          </div>
          <div className="priorities-signals__detail">
            <p>{signal.explanation ?? 'توضیح در دسترس نیست'}</p>
            <div className="priorities-signals__reading">
              <span className="priorities-signals__value"><Reading value={signal.value} unit={signal.unit} /></span>
              <span className="priorities-signals__lifecycle">{lifecycleLabels[signal.lifecycle]}</span>
            </div>
          </div>
          {signal.owner !== undefined && <p>
            مسئول: <bdi>{signal.owner ?? unavailable}</bdi> · اولویت: {signal.priority == null ? unavailable : formatHomeNumber(signal.priority)}
            {signal.observedOn && <> · <time dateTime={signal.observedOn}>{fullDate(signal.observedOn)}</time></>}
          </p>}
          {grouped && <details>
            <summary>سیگنال‌های این گروه</summary>
            <ul>
              {signal.members?.map(member => <li key={member.id}>
                {member.title ?? <bdi>{member.id}</bdi>} · <bdi>{member.scope}</bdi> · <bdi>{member.owner}</bdi>
                {' · '}<Reading value={member.value} unit={member.unit} />
                {member.observedOn && <> · <time dateTime={member.observedOn}>{fullDate(member.observedOn)}</time></>}
                {member.suppressed && ' · کنار گذاشته‌شده از روایت گزارش'}
              </li>)}
            </ul>
          </details>}
        </div>
      </div>
    </li>
  )
}

export function PrioritiesSignals({ signals = [], totals, bounded = false, state }: {
  signals?: readonly SignalItemData[]
  totals?: Readonly<Record<SignalLifecycle | 'total', number | string>>
  bounded?: boolean
  state?: ReactNode
}) {
  const headingId = useId()
  const [filter, setFilter] = useState<SignalFilter>('all')
  const localCounts = { total: signals.length, new: 0, ongoing: 0, escalated: 0 }
  for (const signal of signals) localCounts[signal.lifecycle]++
  const counts = totals ?? localCounts
  const authorizedCount = Number(counts[filter === 'all' ? 'total' : filter])
  const visibleSignals = filter === 'all' ? signals : signals.filter(signal => signal.lifecycle === filter)

  return (
    <section className="priorities-signals" aria-labelledby={headingId} dir="rtl">
      <Panel density="compact" surface="raised">
        <SectionHeader id={headingId} level={2} title={(
          <><BellOutlined aria-hidden="true" /> اولویت‌ها و سیگنال‌ها</>
        )} />
        {state ?? <>
          <dl className="priorities-signals__summary" aria-label="خلاصهٔ وضعیت سیگنال‌ها">
            {lifecycles.map(lifecycle => {
              const Icon = lifecycleIcons[lifecycle]
              return (
                <div className="priorities-signals__summary-card" key={lifecycle}>
                  <dt><Icon aria-hidden="true" /> {lifecycleLabels[lifecycle]}</dt>
                  <dd>{formatValue.format(Number(counts[lifecycle]))}</dd>
                </div>
              )
            })}
          </dl>
          <div>
            <Segmented<SignalFilter> size="small" name={`${headingId}-filter`} aria-label="فیلتر وضعیت سیگنال‌ها"
              options={totals ? filterOptions.map(({ label, value }) => ({
                value, label: `${label} (${formatValue.format(Number(counts[value === 'all' ? 'total' : value]))})`,
              })) : filterOptions} value={filter} onChange={setFilter} />
          </div>
          {bounded && authorizedCount > visibleSignals.length && <p role="status">
            {formatValue.format(visibleSignals.length)} از {formatValue.format(authorizedCount)} سیگنال در فهرست نمایش داده می‌شود.
          </p>}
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
            <PanelState kind="empty" title={authorizedCount > 0
              ? 'سیگنالی از این وضعیت در فهرست دریافتی نیست' : 'سیگنالی در این وضعیت وجود ندارد'} />
          )}
        </>}
      </Panel>
    </section>
  )
}
