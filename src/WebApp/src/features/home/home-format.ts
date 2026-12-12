const numberFormat = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 28 })
const signedFormat = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 28, signDisplay: 'exceptZero' })

export function formatHomeNumber(value: number | string, signed = false) {
  // Intl accepts exact decimal strings. Some TypeScript library versions only declare number and bigint.
  const format = (signed ? signedFormat : numberFormat).format as (input: number | string) => string
  return format(value)
}
