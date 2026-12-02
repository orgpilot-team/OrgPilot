import reference from './reference-data.json' with { type: 'json' }
import type { ExplorerUnit, HistoryRow, SeniorDashboardData, TrendSeries } from '../senior/senior-dashboard-model'

type MetricId = keyof typeof reference.thresholds

const metrics = {
  K_ORG_NET_REV: { label: 'درآمد خالص', name: 'درآمد خالص روزانه', unit: 'میلیون تومان', populationChange: true },
  K_ORG_REV_MTD_ATTAIN: { label: 'تحقق هدف', name: 'تحقق هدف درآمد ماه', unit: 'درصد', populationChange: true },
  K_ORG_ORDERS: { label: 'تعداد سفارش‌ها', name: 'تعداد سفارش‌های ثبت‌شده', unit: 'سفارش', populationChange: true },
  K_ORG_ONTIME: { label: 'تحویل به‌موقع', name: 'تحویل به‌موقع', unit: 'درصد', populationChange: true },
  K_ORG_CSAT: { label: 'رضایت مشتری', name: 'رضایت مشتری', unit: 'از ۵', populationChange: false },
  K_ORG_FRT_MED: { label: 'زمان پاسخ', name: 'میانهٔ زمان اولین پاسخ', unit: 'ساعت', populationChange: false },
} satisfies Record<MetricId, { label: string; name: string; unit: string; populationChange: boolean }>

const metricIds = Object.keys(metrics) as MetricId[]
const { referenceDate, thresholds, support } = reference

const referenceValues = reference.history.at(-1)?.values
if (!referenceValues || metricIds.some((id) => referenceValues[id] === null)) {
  throw new Error('The Senior Dashboard fixture needs six verified values for the reference date.')
}
const snapshot = referenceValues as Record<MetricId, string>

const ranges = [
  { value: 7, label: '۷ روز گذشته' },
  { value: 14, label: '۱۴ روز گذشته' },
  { value: 30, label: '۳۰ روز گذشته' },
  { value: reference.history.length, label: 'همهٔ تاریخچه' },
]

const units: readonly ExplorerUnit[] = [
  { id: 'U_SAL', name: 'فروش', description: 'عملکرد تجاری و کانال‌ها', icon: 'commercial' },
  { id: 'U_OPS', name: 'عملیات', description: 'عملکرد انبار و ارسال', icon: 'operations' },
  { id: 'U_SUP', name: 'پشتیبانی', description: 'عملکرد خدمات مشتری', icon: 'support' },
]

function analysisHistory(metric: MetricId, range: number): TrendSeries {
  const end = reference.history.length
  const current = reference.history.slice(end - range)
  const previous = end >= range * 2 ? reference.history.slice(end - range * 2, end - range) : []
  let comparisonNotice: string | null = null

  if (previous.length !== current.length) {
    comparisonNotice = 'تاریخچهٔ کافی برای مقایسه با دورهٔ قبل وجود ندارد'
  } else if (metrics[metric].populationChange && previous[0].date < reference.marketplaceStart) {
    comparisonNotice = 'پوشش مارکت‌پلیس در این دو دوره یکسان نیست'
  }

  const hasPrevious = comparisonNotice === null
  const rows: HistoryRow[] = current.map((row, index) => ({
    date: row.date,
    current: row.values[metric],
    previousDate: hasPrevious ? previous[index].date : null,
    previous: hasPrevious ? previous[index].values[metric] : null,
  }))
  return { range, rows, hasPrevious, comparisonNotice }
}

export const fixtureScopeId = 'ORG'

export const seniorDashboardFixture: SeniorDashboardData = {
  referenceDate,
  dateNotice: 'در نمونهٔ داده‌های مرجع، فقط همین تاریخ در دسترس است.',
  financial: {
    revenue: snapshot.K_ORG_NET_REV,
    orders: snapshot.K_ORG_ORDERS,
    orderBaseline: support.orderBaseline,
    attainment: snapshot.K_ORG_REV_MTD_ATTAIN,
    attainmentTarget: thresholds.K_ORG_REV_MTD_ATTAIN.target,
    threshold: attainmentThreshold(),
  },
  operational: {
    delivery: snapshot.K_ORG_ONTIME,
    deliveryTarget: thresholds.K_ORG_ONTIME.target,
    deliveryStatus: Number(snapshot.K_ORG_ONTIME) <= thresholds.K_ORG_ONTIME.crit ? 'critical'
      : Number(snapshot.K_ORG_ONTIME) <= thresholds.K_ORG_ONTIME.warn ? 'warning' : 'normal',
    onTime: support.onTime,
    delivered: support.delivered,
    csat: snapshot.K_ORG_CSAT,
    csatTarget: thresholds.K_ORG_CSAT.target,
    responses: support.responses,
    responseTime: snapshot.K_ORG_FRT_MED,
    responseTarget: thresholds.K_ORG_FRT_MED.target,
  },
  trend: {
    ranges,
    defaultRange: 30,
    evidenceScope: 'کل سازمان آرکا',
    evidenceSource: 'پرس‌وجوی مرجع داده‌های آرکا',
    metrics: metricIds.map((id) => ({
      id, label: metrics[id].label, name: metrics[id].name, unit: metrics[id].unit,
      referenceValue: snapshot[id],
      series: ranges.map(({ value }) => analysisHistory(id, value)),
    })),
  },
  units,
}

function attainmentThreshold(): SeniorDashboardData['financial']['threshold'] {
  const { crit, warn } = thresholds.K_ORG_REV_MTD_ATTAIN
  const actual = Number(snapshot.K_ORG_REV_MTD_ATTAIN)
  const value = actual <= crit ? crit : warn
  if (actual > value) return null
  return { value, status: actual <= crit ? 'critical' : 'warning', atThreshold: actual === value }
}
