import type { KpiCardProps } from '../../shared/design-system/patterns/kpi/KpiCard'
import type { ScopedMetric } from './analytics/scoped-dashboard-model'
import { amount } from './analytics/dashboard-format.ts'

const windowLabels = {
  day: 'روزانه', history: 'تا تاریخ مرجع', rolling7: '۷ روزه', rolling30: '۳۰ روزه', 'month-to-date': 'از ابتدای ماه',
}

function reading(value: string | number) {
  return { text: amount(value), numeric: Number(value) }
}

function cardComparison({ id, evaluation, window }: ScopedMetric): KpiCardProps['comparison'] {
  if (evaluation.kind === 'informational') {
    return { variant: 'informational', context: windowLabels[window] }
  }

  const status = evaluation.status === 'normal' ? 'healthy' : evaluation.status ?? 'unavailable'
  const direction = evaluation.direction === 1 ? 'higher' : 'lower'
  const directionLabel = direction === 'higher' ? 'بیشتر بهتر است' : 'کمتر بهتر است'
  if (evaluation.kind === 'weekday-baseline') {
    return {
      variant: 'baseline',
      baseline: evaluation.baseline === null ? undefined : reading(evaluation.baseline),
      context: `مبنای هم‌روز · ${directionLabel}`,
      status,
    }
  }

  const target = reading(evaluation.target)
  const warning = reading(evaluation.warning)
  const critical = reading(evaluation.critical)
  if (id === 'K_OPS_ONTIME') {
    return {
      variant: 'target',
      target,
      showProgress: true,
      context: `${directionLabel} · هشدار ${warning.text} · بحرانی ${critical.text}`,
      status,
    }
  }

  return { variant: 'threshold', target, warning, critical, direction, status }
}

export function toScopedKpiCard(metric: ScopedMetric, corrected: boolean): KpiCardProps {
  const { reference } = metric
  return {
    title: metric.name,
    unit: metric.unit,
    value: reference.status === 'available'
      ? { kind: 'available', ...reading(reference.value) }
      : { kind: reference.status === 'missing-source' ? 'missing' : reference.status },
    comparison: cardComparison(metric),
    corrected,
  }
}
