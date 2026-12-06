import type { DataAvailability, EvaluatedKpi, Severity } from './workflow-control-model'

const percentage = new Intl.NumberFormat('fa-IR', { style: 'percent', maximumFractionDigits: 1 })

export function formatPercentage(value: number) {
  return percentage.format(value / 100)
}

export const availabilityLabels = {
  available: 'داده در دسترس است',
  partial: 'داده ناقص است',
  missing: 'داده در دسترس نیست',
  'not-applicable': 'کاربرد ندارد',
  'empty-eligible-population': 'مورد واجد شرایطی وجود ندارد',
} satisfies Record<DataAvailability, string>

const severityLabels = {
  normal: 'عادی',
  warning: 'هشدار',
  critical: 'بحرانی',
  unknown: 'ارزیابی‌نشده',
} satisfies Record<Severity, string>

export function WorkflowSlaRadial({ kpi }: { kpi: EvaluatedKpi }) {
  const { value, availability, freshness } = kpi.value
  const severity = value === null ? 'unknown' : kpi.severity
  const label = value === null
    ? availabilityLabels[availability]
    : [formatPercentage(value), severityLabels[severity],
      availability === 'partial' && availabilityLabels.partial,
      freshness === 'stale' && 'داده به‌روز نیست'].filter(Boolean).join('، ')

  return (
    <div className="workflow-sla" data-severity={severity} role="img" aria-label={`پایبندی به SLA، ${label}`}>
      <i className="workflow-sla__outer" aria-hidden="true" />
      <i className="workflow-sla__inner" aria-hidden="true" />
      <svg viewBox="0 0 100 100" aria-hidden="true" focusable="false">
        <circle className="workflow-sla__track" cx="50" cy="50" r="41" strokeWidth="6.875" />
        {value !== null && value > 0 && (
          <circle className="workflow-sla__arc" cx="50" cy="50" r="41" pathLength="100"
            strokeWidth="6.25" strokeDasharray={value === 100 ? undefined : `${value} ${100 - value}`}
            transform="rotate(-90 50 50)" />
        )}
      </svg>
      <div className="workflow-sla__text" aria-hidden="true">
        <strong>{value === null ? '—' : formatPercentage(value)}</strong>
        <span>{severity === 'warning' || severity === 'critical' ? `SLA · ${severityLabels[severity]}` : 'SLA'}</span>
      </div>
    </div>
  )
}
