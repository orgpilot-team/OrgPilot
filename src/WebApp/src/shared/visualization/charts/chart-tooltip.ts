import './chart-tooltip.css'

export type TooltipRow = { label: string; value: string | null; missingLabel?: string; color?: string }

export function tooltipContent(title: string, rows: TooltipRow[]) {
  const content = document.createElement('div')
  content.className = 'didrah-sales-chart-tooltip'
  content.dir = 'rtl'
  const heading = document.createElement('strong')
  heading.textContent = title
  content.append(heading)

  for (const { label, value, missingLabel, color } of rows) {
    const row = document.createElement('div')
    const name = document.createElement('span')
    const amount = document.createElement('bdi')
    if (color) {
      const key = document.createElement('i')
      key.className = 'didrah-sales-chart-tooltip-key'
      key.style.borderColor = color
      key.setAttribute('aria-hidden', 'true')
      name.append(key)
    }
    name.append(label)
    amount.dir = value === null ? 'rtl' : 'ltr'
    amount.textContent = value ?? missingLabel ?? 'ثبت نشده'
    row.append(name, amount)
    content.append(row)
  }
  return content
}
