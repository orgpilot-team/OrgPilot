import type { KpiResult } from '../analytics/dashboard-analytics-model'

export function dashboardTrendSeries(history: readonly { date: string; current: KpiResult }[], range: number,
  populationChange?: string) {
  const end = history.length
  const current = range === 0 ? history : history.slice(-range)
  const previous = range > 0 && end >= range * 2 ? history.slice(end - range * 2, end - range) : []
  const missingCurrent = current.some((row) => row.current.value === null)
  let coverageNotice: string | null = null
  if (range > current.length) {
    coverageNotice = 'تاریخچهٔ موجود کوتاه‌تر از بازهٔ انتخاب‌شده است'
  } else if (missingCurrent) {
    coverageNotice = 'در بخشی از این بازه، مقدار عددی برای شاخص وجود ندارد'
  }

  let comparisonNotice: string | null = null
  if (previous.length !== current.length) {
    comparisonNotice = 'تاریخچهٔ کافی برای مقایسه با دورهٔ قبل وجود ندارد'
  } else if (populationChange && previous[0].date < populationChange && current.at(-1)!.date >= populationChange) {
    comparisonNotice = 'پوشش مارکت‌پلیس در این دو دوره یکسان نیست'
  } else if (missingCurrent || previous.some((row) => row.current.value === null)) {
    comparisonNotice = 'دادهٔ کافی برای مقایسهٔ معتبر این دو دوره وجود ندارد'
  }

  const hasPrevious = comparisonNotice === null
  const rows = current.map((row, index) => ({
    date: row.date,
    current: { ...row.current },
    previousDate: hasPrevious ? previous[index].date : null,
    previous: hasPrevious ? previous[index].current.value : null,
  }))
  return { range, rows, hasPrevious, coverageNotice, comparisonNotice }
}
