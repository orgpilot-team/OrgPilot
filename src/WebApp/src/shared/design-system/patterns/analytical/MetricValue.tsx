import type { ReactNode } from 'react'
import './analytical-row.css'

const availabilityLabels = {
  missing: 'ثبت نشده',
  unavailable: 'در دسترس نیست',
  'not-computable': 'قابل محاسبه نیست',
  'not-applicable': 'کاربرد ندارد',
}

const severityLabels = {
  normal: 'عادی',
  warning: 'هشدار',
  critical: 'بحرانی',
  unknown: 'ارزیابی‌نشده',
}

export type AnalyticalSeverity = keyof typeof severityLabels

type MetricValueProps = {
  reading: { text: string; unit?: string } | { availability: keyof typeof availabilityLabels; label?: string }
  evaluation?: { severity: AnalyticalSeverity; label?: string }
  targetDeviation?: string
  action?: ReactNode
}

export function MetricValue({ reading, evaluation, targetDeviation, action }: MetricValueProps) {
  return (
    <div className="didrah-metric-value">
      {'text' in reading ? (
        <p className="didrah-metric-reading">
          <strong><bdi>{reading.text}</bdi></strong>
          {reading.unit && <span className="didrah-metric-unit">{reading.unit}</span>}
        </p>
      ) : <p className="didrah-metric-unavailable">{reading.label ?? availabilityLabels[reading.availability]}</p>}
      {evaluation && (
        <p className="didrah-metric-status">
          {evaluation.label && <span>{evaluation.label}</span>}
          <strong data-severity={evaluation.severity}>{severityLabels[evaluation.severity]}</strong>
        </p>
      )}
      {targetDeviation && <p className="didrah-metric-deviation">{targetDeviation}</p>}
      {action && <div className="didrah-metric-action">{action}</div>}
    </div>
  )
}
