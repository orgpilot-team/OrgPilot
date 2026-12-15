const persianDay = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'persian', numberingSystem: 'latn', day: 'numeric', timeZone: 'UTC',
})
const persianMonthTitle = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'persian', month: 'long', year: 'numeric', timeZone: 'UTC',
})
const dayMs = 86_400_000

function utcDay(date: string) {
  return new Date(`${date}T00:00:00Z`)
}

function isoDay(date: Date) {
  return date.toISOString().slice(0, 10)
}

function startOfMonth(date: Date) {
  return new Date(date.getTime() - (Number(persianDay.format(date)) - 1) * dayMs)
}

function nextMonth(start: Date) {
  // Every Persian month has 29–31 days. This lands inside the following month.
  return startOfMonth(new Date(start.getTime() + 32 * dayMs))
}

export function shiftPersianMonth(date: string, direction: -1 | 1) {
  const start = startOfMonth(utcDay(date))
  const shifted = direction === 1 ? nextMonth(start) : startOfMonth(new Date(start.getTime() - dayMs))
  return isoDay(shifted)
}

export function persianMonth(date: string) {
  const start = startOfMonth(utcDay(date))
  const length = (nextMonth(start).getTime() - start.getTime()) / dayMs
  const blanks = (start.getUTCDay() + 1) % 7
  const cells = Array.from({ length: Math.ceil((blanks + length) / 7) * 7 }, (_, index) => {
    const offset = index - blanks
    return offset >= 0 && offset < length ? isoDay(new Date(start.getTime() + offset * dayMs)) : null
  })
  const parts = persianMonthTitle.formatToParts(start)
  const title = ['month', 'year'].map(type => parts.find(part => part.type === type)?.value).join(' ')
  return { title, cells }
}
