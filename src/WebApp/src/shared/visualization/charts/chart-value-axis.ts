export type SalesChartValueAxis = { min: number; max: number; interval: number }

export function axisRange(values: readonly (number | null)[]): SalesChartValueAxis {
  let low = 0
  let high = 0
  for (const value of values) {
    if (value === null) continue
    low = Math.min(low, value)
    high = Math.max(high, value)
  }
  const gap = (high - low) / 4 || .25
  const base = 10 ** Math.floor(Math.log10(gap))
  const unit = [1, 2, 2.5, 5, 10].find((step) => step >= gap / base) ?? 10
  const interval = unit * base
  return {
    min: Math.floor(low / interval) * interval || 0,
    max: Math.ceil(high / interval) * interval || (low === 0 ? interval * 4 : 0),
    interval,
  }
}
