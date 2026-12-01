import reference from './reference-data.json'

export type MetricId = keyof typeof reference.thresholds

export const metrics = {
  K_ORG_NET_REV: { label: 'درآمد خالص', name: 'درآمد خالص روزانه', unit: 'میلیون تومان', populationChange: true },
  K_ORG_REV_MTD_ATTAIN: { label: 'تحقق هدف', name: 'تحقق هدف درآمد ماه', unit: 'درصد', populationChange: true },
  K_ORG_ORDERS: { label: 'تعداد سفارش‌ها', name: 'تعداد سفارش‌های ثبت‌شده', unit: 'سفارش', populationChange: true },
  K_ORG_ONTIME: { label: 'تحویل به‌موقع', name: 'تحویل به‌موقع', unit: 'درصد', populationChange: true },
  K_ORG_CSAT: { label: 'رضایت مشتری', name: 'رضایت مشتری', unit: 'از ۵', populationChange: false },
  K_ORG_FRT_MED: { label: 'زمان پاسخ', name: 'میانهٔ زمان اولین پاسخ', unit: 'ساعت', populationChange: false },
} satisfies Record<MetricId, { label: string; name: string; unit: string; populationChange: boolean }>

export const metricIds = Object.keys(metrics) as MetricId[]
export const { referenceDate, thresholds, support } = reference

const referenceValues = reference.history.at(-1)?.values
if (!referenceValues || metricIds.some((id) => referenceValues[id] === null)) {
  throw new Error('The Senior Dashboard fixture needs six verified values for the reference date.')
}
export const snapshot = referenceValues as Record<MetricId, string>

const gregorian = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'gregory', timeZone: 'UTC', day: 'numeric', month: 'long', year: 'numeric',
})
const chartDate = new Intl.DateTimeFormat('fa-IR', {
  calendar: 'persian', timeZone: 'UTC', day: 'numeric', month: 'long',
})
const digits = '۰۱۲۳۴۵۶۷۸۹'

export function amount(value: string | number) {
  return String(value).replace(/[0-9.]/g, (char) => char === '.' ? '٫' : digits[Number(char)])
}

export function fullDate(date: string) {
  return gregorian.format(new Date(`${date}T12:00:00Z`))
}

export function shortDate(date: string) {
  return chartDate.format(new Date(`${date}T12:00:00Z`))
}

export const ranges = [
  { value: 7, label: '۷ روز گذشته' },
  { value: 14, label: '۱۴ روز گذشته' },
  { value: 30, label: '۳۰ روز گذشته' },
  { value: reference.history.length, label: 'همهٔ تاریخچه' },
]

export type HistoryRow = {
  date: string
  previousDate: string | null
  current: string | null
  previous: string | null
}

export function analysisHistory(metric: MetricId, range: number, compare: boolean) {
  const end = reference.history.length
  const current = reference.history.slice(end - range)
  const previous = end >= range * 2 ? reference.history.slice(end - range * 2, end - range) : []
  let comparisonNotice: string | null = null

  if (compare) {
    if (previous.length !== current.length) {
      comparisonNotice = 'تاریخچهٔ کافی برای مقایسه با دورهٔ قبل وجود ندارد'
    } else if (metrics[metric].populationChange && previous[0].date < reference.marketplaceStart) {
      comparisonNotice = 'پوشش مارکت‌پلیس در این دو دوره یکسان نیست'
    }
  }

  const hasPrevious = compare && comparisonNotice === null
  const rows: HistoryRow[] = current.map((row, index) => ({
    date: row.date,
    current: row.values[metric],
    previousDate: hasPrevious ? previous[index].date : null,
    previous: hasPrevious ? previous[index].values[metric] : null,
  }))
  return { rows, hasPrevious, comparisonNotice }
}
