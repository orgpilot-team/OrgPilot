const persianDate = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'persian', numberingSystem: 'arabext', timeZone: 'UTC', dateStyle: 'long',
})

export function fullDate(date: string) {
  return persianDate.format(new Date(`${date}T12:00:00Z`))
}

// Localize ISO date categories only; preserve semantic labels and identifiers.
export function chartCategoryDate(category: { id: string; labelFa: string }) {
  return category.labelFa === category.id && /^\d{4}-\d{2}-\d{2}$/.test(category.id) &&
    Number.isFinite(Date.parse(category.id)) ? fullDate(category.id) : category.labelFa
}
