import type { MissingKpiStatus } from './dashboard-analytics-model'
export { fullDate } from '../../../shared/design-system/patterns/reference-date-format.ts'

const missingKpiLabels = {
  'missing-source': 'داده دریافت نشده',
  'not-computable': 'قابل محاسبه نیست',
  unavailable: 'نتیجه در دسترس نیست',
} satisfies Record<MissingKpiStatus, string>

export function missingKpiLabel(status: MissingKpiStatus) {
  return missingKpiLabels[status]
}

const persianDateOptions = { calendar: 'persian', numberingSystem: 'arabext', timeZone: 'UTC' } as const
const chartDate = new Intl.DateTimeFormat('fa-IR', { ...persianDateOptions, day: 'numeric', month: 'long' })
const digits = '۰۱۲۳۴۵۶۷۸۹'

export function amount(value: string | number) {
  return String(value).replace(/[0-9.]/g, (char) => char === '.' ? '٫' : digits[Number(char)])
}

export function shortDate(date: string) {
  return chartDate.format(new Date(`${date}T12:00:00Z`))
}
