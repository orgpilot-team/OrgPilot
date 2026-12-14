const publishedAt = new Intl.DateTimeFormat('fa-IR', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Tehran' })
const number = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 28 })
const percent = new Intl.NumberFormat('fa-IR', { style: 'percent', maximumFractionDigits: 2 })

export function publicationDate(instant: string) {
  return publishedAt.format(new Date(instant))
}

export function versionLabel(kind: string) {
  if (kind === 'as_reported') return 'نسخهٔ اولیه'
  if (kind === 'restated') return 'نسخهٔ اصلاح‌شده'
  return 'نسخهٔ منتشرشده'
}

export function confidenceLabel(value: number) {
  return percent.format(value)
}

export function publishedValue(value: string) {
  // Intl accepts decimal strings and handles them without first converting them to JS numbers.
  return number.format(value as unknown as number)
}
