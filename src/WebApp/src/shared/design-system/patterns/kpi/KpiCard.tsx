import { lazy, Suspense, useId } from 'react'
import type { CSSProperties } from 'react'
import type { CompactHistory } from '../../../visualization/charts/CompactHistoryChart'
import './kpi-card.css'

const CompactHistoryChart = lazy(async () => ({
  default: (await import('../../../visualization/charts/CompactHistoryChart')).CompactHistoryChart,
}))

type KpiReading = {
  /** Localized value with its display precision. */
  text: string
  /** Optional position on the same numeric scale as the other readings. */
  numeric?: number
}

const availabilityLabels = {
  missing: 'ثبت نشده',
  unavailable: 'در دسترس نیست',
  'not-computable': 'قابل محاسبه نیست',
}

type KpiObservation = ({ kind: 'available' } & KpiReading) | { kind: keyof typeof availabilityLabels }

const statusDetails = {
  healthy: { text: 'عادی', symbol: '✓' },
  warning: { text: 'هشدار', symbol: '!' },
  critical: { text: 'بحرانی', symbol: '×' },
  unavailable: { text: 'ارزیابی ناموجود', symbol: '—' },
}

type KpiStatus = keyof typeof statusDetails

type FixedReference = {
  target?: KpiReading
  status: KpiStatus
} & (
  | { variant: 'target'; showProgress?: boolean; context?: string }
  | {
      variant: 'threshold'
      direction: 'higher' | 'lower'
      warning?: KpiReading
      critical?: KpiReading
    }
)

type KpiComparison =
  | FixedReference
  | {
      variant: 'baseline'
      baseline?: KpiReading
      deviation?: string
      history?: CompactHistory
      context?: string
      status: KpiStatus
    }
  | { variant: 'informational'; context: string }

export type KpiCardProps = {
  title: string
  unit: string
  value: KpiObservation
  comparison: KpiComparison
  corrected?: boolean
}

function Reading({ reading }: { reading: KpiReading }) {
  return <bdi dir="ltr">{reading.text}</bdi>
}

function ScaleMarkers({ readings }: {
  readings: readonly { kind: string; reading?: KpiReading }[]
}) {
  const markers = readings.flatMap(({ kind, reading }) =>
    reading?.numeric !== undefined && Number.isFinite(reading.numeric) ? [{ kind, value: reading.numeric }] : [],
  )
  if (markers.length < 2) return null
  const values = markers.map(({ value }) => value)
  const min = Math.min(...values)
  const max = Math.max(...values)
  // Normalize first so distant finite endpoints cannot overflow the span.
  const magnitude = Math.max(Math.abs(min), Math.abs(max)) || 1
  const start = min / magnitude
  const span = max / magnitude - start

  return (
    <div className="didrah-kpi-threshold-scale" aria-hidden="true">
      {markers.map(({ kind, value }) => (
        <span
          key={kind}
          data-marker={kind}
          style={{ '--kpi-position': `${span ? ((value / magnitude - start) / span) * 100 : 50}%` } as CSSProperties}
        />
      ))}
    </div>
  )
}

function Comparison({ comparison, value }: { comparison: KpiComparison; value: KpiObservation }) {
  const actual = value.kind === 'available' ? value : undefined
  switch (comparison.variant) {
    case 'target': {
      const { target, context, showProgress } = comparison
      const actualNumber = actual?.numeric
      const targetNumber = target?.numeric
      const scale = showProgress &&
        actualNumber !== undefined && Number.isFinite(actualNumber) && actualNumber >= 0 &&
        targetNumber !== undefined && Number.isFinite(targetNumber) && targetNumber > 0
        ? Math.max(actualNumber, targetNumber)
        : undefined
      return (
        <>
          <div className="didrah-kpi-reference">
            <span>هدف</span>
            {target ? <strong><Reading reading={target} /></strong> : <span>در دسترس نیست</span>}
          </div>
          {scale !== undefined && actualNumber !== undefined && targetNumber !== undefined && (
            <div className="didrah-kpi-progress" aria-hidden="true">
              <span style={{ inlineSize: `${actualNumber / scale * 100}%` }} />
              <i style={{ insetInlineStart: `${targetNumber / scale * 100}%` }} />
            </div>
          )}
          {context && <p className="didrah-kpi-context" title={context}>{context}</p>}
        </>
      )
    }
    case 'threshold': {
      const references = [
        { kind: 'target', label: 'هدف', reading: comparison.target },
        { kind: 'warning', label: 'هشدار', reading: comparison.warning },
        { kind: 'critical', label: 'بحرانی', reading: comparison.critical },
      ]
      const applicable = references.filter(({ reading }) => reading !== undefined)
      return (
        <>
          <p className="didrah-kpi-direction">
            {comparison.direction === 'higher' ? 'بیشتر بهتر است' : 'کمتر بهتر است'}
          </p>
          <ScaleMarkers readings={[...applicable, { kind: 'actual', reading: actual }]} />
          {applicable.length ? (
            <dl className="didrah-kpi-thresholds">
              {applicable.map(({ kind, label, reading }) => (
                <div key={kind} data-reference={kind}>
                  <dt>{label}</dt>
                  <dd>{reading && <Reading reading={reading} />}</dd>
                </div>
              ))}
            </dl>
          ) : <p className="didrah-kpi-context">آستانه‌ها در دسترس نیستند</p>}
        </>
      )
    }
    case 'baseline':
      return (
        <>
          <div className="didrah-kpi-reference">
            <span>خط مبنای تاریخی</span>
            {comparison.baseline
              ? <strong><Reading reading={comparison.baseline} /></strong>
              : <span>در دسترس نیست</span>}
          </div>
          {comparison.deviation !== undefined && (
            <div className="didrah-kpi-reference">
              <span>انحراف</span>
              <strong><bdi>{comparison.deviation}</bdi></strong>
            </div>
          )}
          {comparison.history ? (
            <Suspense fallback={null}>
              <CompactHistoryChart history={comparison.history} />
            </Suspense>
          ) : comparison.context && <p className="didrah-kpi-context" title={comparison.context}>{comparison.context}</p>}
        </>
      )
    case 'informational':
      return <p className="didrah-kpi-context" title={comparison.context}>{comparison.context}</p>
  }
}

export function KpiCard({ title, unit, value, comparison, corrected }: KpiCardProps) {
  const titleId = useId()
  const status = comparison.variant === 'informational' ? undefined : statusDetails[comparison.status]

  return (
    <article className="didrah-kpi-card" aria-labelledby={titleId} dir="rtl">
      <p id={titleId} className="didrah-kpi-title" title={title}>{title}</p>
      <div className="didrah-kpi-observation">
        {value.kind === 'available' ? (
          <strong className="didrah-kpi-value" data-long={value.text.length > 12 || undefined}>
            <Reading reading={value} />
          </strong>
        ) : <strong className="didrah-kpi-unavailable">{availabilityLabels[value.kind]}</strong>}
        <span className="didrah-kpi-unit">{unit}</span>
      </div>
      <div className="didrah-kpi-comparison">
        <Comparison comparison={comparison} value={value} />
      </div>
      {(status || corrected) && (
        <footer className="didrah-kpi-footer">
          {status && comparison.variant !== 'informational' && (
            <span className="didrah-kpi-status" data-status={comparison.status}>
              <span aria-hidden="true">{status.symbol}</span> {status.text}
            </span>
          )}
          {corrected && <span className="didrah-kpi-corrected">دادهٔ اصلاح‌شده</span>}
        </footer>
      )}
    </article>
  )
}
