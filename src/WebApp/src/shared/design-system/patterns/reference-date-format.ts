const persianDate = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'persian', numberingSystem: 'arabext', timeZone: 'UTC', dateStyle: 'long',
})

export function fullDate(date: string) {
  return persianDate.format(new Date(`${date}T12:00:00Z`))
}
