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

// Focused line axes are presentation-only. Keep the existing zero-inclusive
// scale for columns and for callers that do not opt in.
export function lineAxisRanges(values: readonly (number | null)[], unit: string) {
  let low = Infinity
  let high = -Infinity
  for (const value of values) {
    if (value === null || !Number.isFinite(value)) continue
    low = Math.min(low, value)
    high = Math.max(high, value)
  }
  const boundedPercentage = unit === '%' && low >= 0 && high <= 100
  const full = boundedPercentage ? { min: 0, max: 100, interval: 25 } : axisRange(values)
  if (!(high > low) || !Number.isFinite(high - low)) return { full, focused: full }

  // A minimum relative span avoids turning negligible variation into a cliff.
  // Percentages retain at least one percentage point of visible range.
  const span = Math.max((high - low) * 1.25, boundedPercentage ? 1 : Math.max(Math.abs(low), Math.abs(high)) * .01, .00004)
  const gap = span / 4
  const base = 10 ** Math.floor(Math.log10(gap))
  const interval = ([1, 2, 2.5, 5, 10].find(step => step >= gap / base) ?? 10) * base
  const center = Math.round((low / 2 + high / 2) / interval)
  const round = (tick: number) => Number((tick * interval).toPrecision(15))
  let min = round(Math.min(center - 2, Math.floor(low / interval)))
  let max = round(Math.max(center + 2, Math.ceil(high / interval)))
  if (boundedPercentage) {
    min = Math.max(0, min)
    max = Math.min(100, max)
  } else {
    // Do not imply negative values for a wholly nonnegative series (or vice versa).
    if (low >= 0) min = Math.max(0, min)
    if (high <= 0) max = Math.min(0, max)
  }
  if (![min, max, interval].every(Number.isFinite) || interval <= 0 ||
      min > low || max < high || max <= min || max - min >= full.max - full.min) {
    return { full, focused: full }
  }
  return { full, focused: { min, max, interval } }
}
