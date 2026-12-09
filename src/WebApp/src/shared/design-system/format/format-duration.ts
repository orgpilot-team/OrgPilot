const wholeNumber = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 0 })

/** Format elapsed hours as Persian text without changing the source precision. */
export function formatDuration(hours: number | null | undefined) {
  if (hours == null || !Number.isFinite(hours) || hours < 0) return undefined

  const totalMinutes = Math.round(hours * 60)
  if (!Number.isFinite(totalMinutes)) return undefined
  const wholeHours = Math.floor(totalMinutes / 60)
  const minutes = totalMinutes % 60
  const hoursText = wholeHours > 0 ? `${wholeNumber.format(wholeHours)} ساعت` : undefined
  const minutesText = minutes > 0 || !hoursText ? `${wholeNumber.format(minutes)} دقیقه` : undefined
  return [hoursText, minutesText].filter(Boolean).join(' و ')
}
