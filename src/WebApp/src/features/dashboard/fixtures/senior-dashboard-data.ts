import reference from './reference-data.json' with { type: 'json' }
import type { KpiResult, ScopeEntry } from '../analytics/dashboard-analytics-model'
import { isMissingKpiStatus } from '../analytics/dashboard-api-validation.ts'
import { dashboardRanges } from '../analytics/scoped-dashboard-model.ts'
import type { SeniorDashboardMockResponse } from '../senior/senior-dashboard-api'
import type { SeniorDashboardData } from '../senior/senior-dashboard-model'
import { dashboardTrendSeries } from './dashboard-trend-fixture.ts'

type MetricId = keyof typeof reference.thresholds
type ReferenceRow = { date: string; values: Record<MetricId, string | null>; missing?: Partial<Record<MetricId, string>> }
type ReferenceSnapshot = SeniorDashboardMockResponse['dates'][number] & {
  support: { orderBaseline: number | null; onTime: number | null; delivered: number | null; responses: number | null }
  monthDay: number
  unitIds: readonly string[]
  historyOverrides: readonly ReferenceRow[]
  correction?: SeniorDashboardData['correction']
}

const metrics = {
  K_ORG_NET_REV: { label: 'درآمد خالص', name: 'درآمد خالص روزانه', populationChange: true },
  K_ORG_REV_MTD_ATTAIN: { label: 'تحقق هدف', name: 'تحقق هدف درآمد ماه', populationChange: true },
  K_ORG_ORDERS: { label: 'تعداد سفارش‌ها', name: 'تعداد سفارش‌های ثبت‌شده', populationChange: true },
  K_ORG_ONTIME: { label: 'تحویل به‌موقع', name: 'تحویل به‌موقع', populationChange: true },
  K_ORG_CSAT: { label: 'رضایت مشتری', name: 'رضایت مشتری', populationChange: false },
  K_ORG_FRT_MED: { label: 'زمان پاسخ', name: 'میانهٔ زمان اولین پاسخ', populationChange: false },
} satisfies Record<MetricId, { label: string; name: string; populationChange: boolean }>

const metricIds = Object.keys(metrics) as MetricId[]
const { thresholds, marketplaceStart } = reference

const units: readonly ScopeEntry[] = [
  { id: 'U_SAL', name: 'فروش', description: 'عملکرد تجاری و کانال‌ها', icon: 'commercial' },
  { id: 'U_OPS', name: 'عملیات', description: 'عملکرد انبار و ارسال', icon: 'operations' },
  { id: 'U_SUP', name: 'پشتیبانی', description: 'عملکرد خدمات مشتری', icon: 'support' },
]

const snapshots = [...reference.snapshots].sort((a, b) => b.referenceDate.localeCompare(a.referenceDate))
const beforeArrivalSnapshots = [
  reference.beforeArrival,
  ...snapshots.filter((snapshot) => snapshot.referenceDate < reference.beforeArrival.referenceDate),
]

function readKpiResult(row: ReferenceRow, id: MetricId): KpiResult {
  const value = row.values[id]
  const status = row.missing?.[id]
  if (value !== null && status === undefined) return { status: 'available', value }
  if (value === null && isMissingKpiStatus(status)) return { status, value }
  throw new Error(`Invalid fixture result for ${id} on ${row.date}`)
}

function businessStatus(value: string | null, metric: MetricId, monthDay: number) {
  const { crit, warn, direction, rule } = thresholds[metric]
  if (value === null || crit === null || warn === null || rule === 'threshold_from_day8' && monthDay < 8) return null

  const actual = Number(value)
  if (actual * direction <= crit * direction) return 'critical'
  if (actual * direction <= warn * direction) return 'warning'
  return 'normal'
}

function attainmentThreshold(value: string | null, monthDay: number): SeniorDashboardData['financial']['threshold'] {
  const status = businessStatus(value, 'K_ORG_REV_MTD_ATTAIN', monthDay)
  if (!status || status === 'normal') return null

  const { crit, warn } = thresholds.K_ORG_REV_MTD_ATTAIN
  const threshold = status === 'critical' ? crit : warn
  return threshold === null ? null : { value: threshold, status, atThreshold: Number(value) === threshold }
}

function unit(metric: MetricId) {
  return thresholds[metric].unit === '%' ? 'درصد' : thresholds[metric].unit
}

export function selectReferenceSnapshot(date: string | null, beforeArrival: boolean) {
  const available: readonly ReferenceSnapshot[] = beforeArrival ? beforeArrivalSnapshots : snapshots
  const selected = date ? available.find(({ referenceDate }) => referenceDate === date) : available[0]
  if (!selected) return null
  return { available, selected }
}

export function readSeniorDashboardFixture(
  date: string | null,
  beforeArrival: boolean,
  visibleChildren: ReadonlySet<string>,
): Pick<SeniorDashboardMockResponse, 'dates' | 'snapshot' | 'historyStart' | 'sections'> | null {
  const referenceSelection = selectReferenceSnapshot(date, beforeArrival)
  if (!referenceSelection) return null
  const { available, selected } = referenceSelection

  const { referenceDate, dataCutoff, revisionMorning, snapshotId, support, monthDay, unitIds } = selected
  const overrides = new Map(selected.historyOverrides.map((row) => [row.date, row]))
  const history = reference.history.filter((row) => row.date <= referenceDate)
    .map((row) => overrides.get(row.date) ?? row)
  const snapshot = history.at(-1)
  if (snapshot?.date !== referenceDate) return null

  const value = (metric: MetricId) => readKpiResult(snapshot, metric)
  return {
    dates: available.map(({ referenceDate, dataCutoff, revisionMorning, snapshotId }) => ({
      referenceDate, dataCutoff, revisionMorning, snapshotId,
    })),
    snapshot: { referenceDate, dataCutoff, revisionMorning, snapshotId, correction: selected.correction ?? null },
    historyStart: history[0].date,
    sections: {
      financial: {
        revenue: value('K_ORG_NET_REV'),
        revenueUnit: unit('K_ORG_NET_REV'),
        orders: value('K_ORG_ORDERS'),
        ordersUnit: unit('K_ORG_ORDERS'),
        orderBaseline: support.orderBaseline,
        attainment: value('K_ORG_REV_MTD_ATTAIN'),
        attainmentUnit: unit('K_ORG_REV_MTD_ATTAIN'),
        attainmentTarget: thresholds.K_ORG_REV_MTD_ATTAIN.target,
        threshold: attainmentThreshold(snapshot.values.K_ORG_REV_MTD_ATTAIN, monthDay),
      },
      operational: {
        delivery: value('K_ORG_ONTIME'),
        deliveryUnit: unit('K_ORG_ONTIME'),
        deliveryTarget: thresholds.K_ORG_ONTIME.target,
        deliveryStatus: businessStatus(snapshot.values.K_ORG_ONTIME, 'K_ORG_ONTIME', monthDay),
        onTime: support.onTime,
        delivered: support.delivered,
        csat: value('K_ORG_CSAT'),
        csatUnit: unit('K_ORG_CSAT'),
        csatTarget: thresholds.K_ORG_CSAT.target,
        responses: support.responses,
        responseTime: value('K_ORG_FRT_MED'),
        responseUnit: unit('K_ORG_FRT_MED'),
        responseTarget: thresholds.K_ORG_FRT_MED.target,
      },
      trend: {
        ranges: dashboardRanges,
        defaultRange: 30,
        evidenceScope: 'کل سازمان آرکا',
        evidenceSource: 'پرس‌وجوی مرجع داده‌های آرکا',
        metrics: metricIds.map((id) => {
          const observations = history.map((row) => ({ date: row.date, current: readKpiResult(row, id) }))
          const coverageChange = metrics[id].populationChange ? marketplaceStart : undefined
          return {
            id, label: metrics[id].label, name: metrics[id].name, unit: unit(id), reference: value(id),
            series: dashboardRanges.map(({ value }) => dashboardTrendSeries(observations, value, coverageChange)),
          }
        }),
      },
      units: units.filter(({ id }) => unitIds.includes(id) && visibleChildren.has(id)),
    },
  }
}
