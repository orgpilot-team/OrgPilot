import type { BottleneckAssessment, Severity } from './workflow-control-model'

export const workflowCount = new Intl.NumberFormat('fa-IR')
export const severityLabels = {
  normal: 'عادی',
  warning: 'هشدار',
  critical: 'بحرانی',
  unknown: 'ارزیابی‌نشده',
  undefined: 'بدون سطح هشدار',
} satisfies Record<Severity, string>

export const bottleneckLabels = {
  detected: 'گلوگاه شناسایی شد',
  'not-detected': 'گلوگاه شناسایی نشد',
  unknown: 'نامشخص',
  'not-applicable': 'بدون کاربرد',
} satisfies Record<BottleneckAssessment['outcome'], string>
