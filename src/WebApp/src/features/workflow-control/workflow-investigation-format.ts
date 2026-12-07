import type { Severity } from './workflow-control-model'

export const workflowCount = new Intl.NumberFormat('fa-IR')
const hours = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 2 })

export function formatHours(value: number) {
  return `${hours.format(value)} ساعت`
}

export const severityLabels = {
  normal: 'عادی',
  warning: 'هشدار',
  critical: 'بحرانی',
  unknown: 'ارزیابی‌نشده',
} satisfies Record<Severity, string>
