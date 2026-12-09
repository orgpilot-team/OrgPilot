import type { ComponentProps } from 'react'
import { AnalyticalRow, AnalyticalRows } from '../../shared/design-system/patterns/analytical/AnalyticalRow'
import { MetricValue } from '../../shared/design-system/patterns/analytical/MetricValue'
import { formatDuration } from '../../shared/design-system/format/format-duration'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { CategoryBreakdown } from '../../shared/visualization/analytical/CategoryBreakdown'
import { FlowBalance } from '../../shared/visualization/analytical/FlowBalance'
import { RatioBreakdown } from '../../shared/visualization/analytical/RatioBreakdown'
import { TargetComparison } from '../../shared/visualization/analytical/TargetComparison'
import { axisRange } from '../../shared/visualization/charts/chart-value-axis'
import { availabilityLabels } from './WorkflowSlaRadial'
import {
  dimensionLabel, groupLabels, measureText, metricDescriptions, metricUnit, populationLabel, readingText, stageTiming,
} from './workflow-analytical-labels'
import type { ObservationPeriod, WorkflowId, WorkflowSnapshot, WorkflowStage } from './workflow-control-model'
import { ratioGroups, stageAnalytics } from './workflow-stage-analytics'
import type { StageMetric } from './workflow-stage-analytics'

const tehranClock = new Intl.DateTimeFormat('fa-IR', { timeZone: 'Asia/Tehran', hour: '2-digit', minute: '2-digit' })
const tehranDate = new Intl.DateTimeFormat('fa-IR', { timeZone: 'Asia/Tehran', calendar: 'persian', dateStyle: 'long' })

function observationWindow(period: ObservationPeriod) {
  if (period.kind === 'as-of') {
    const instant = new Date(period.at)
    const closing = period.basis === 'end-of-business-day' || period.basis === 'proposal-backlog'
    const time = period.basis === 'start-of-business-day' ? `آغاز ${tehranDate.format(instant)}`
      : closing ? `پایان ${tehranDate.format(instant.getTime() - (period.boundary === 'exclusive' ? 1 : 0))}`
      : `${tehranDate.format(instant)}، ساعت ${tehranClock.format(instant)}`
    return { label: 'برش مشاهده', value: <time dateTime={period.at}>{time}</time> }
  }
  const end = <time dateTime={period.endDate}>{fullDate(period.endDate)}</time>
  if (period.kind === 'day') return { label: 'روز مشاهده', value: end }
  return {
    label: 'پنجرهٔ مشاهده',
    value: <><time dateTime={period.startDate}>{fullDate(period.startDate)}</time> تا {end}</>,
  }
}

function metricTitle(metric: StageMetric, stage: WorkflowStage) {
  const { result, definition } = metric
  const timing = stageTiming[stage.id]
  if (result.metricId === 'stage.completed') return timing.completion
  if (result.metricId === 'stage.open') return timing.active || definition.label
  if (result.metricId === 'stage.missing-promise') return result.populationId === 'WF1.4:closing'
    ? 'در مسیر بدون وعدهٔ تحویل' : 'تحویل‌شده بدون وعدهٔ تحویل'
  if (result.metricId === 'stage.unknown-route') return metric.population.period.kind === 'as-of'
    ? 'مسیر نامعلوم در برش مشاهده' : 'مسیر نامعلوم هنگام حل'
  if (result.metricId === 'stage.elapsed-median' || result.metricId.startsWith('stage.elapsed-median.')) {
    return `میانهٔ زمان ${timing.interval}`
  }
  return definition.label
}

function metricDescription(metric: StageMetric, stage: WorkflowStage) {
  const { result, population } = metric
  if (result.metricId === 'stage.elapsed-median' || result.metricId.startsWith('stage.elapsed-median.')) {
    return `فاصلهٔ ${stageTiming[stage.id].interval} برای تکمیل‌های معتبر.`
  }
  return metricDescriptions[result.metricId] ?? populationLabel(population.period, population.grain)
}

function severity(metric: StageMetric) {
  const { rule } = metric.definition
  const { severity } = metric.result.evaluation
  return rule.kind === 'informational' || severity === 'undefined' ? undefined : severity
}

function MetricSummary({ metric }: { metric: StageMetric }) {
  const { value, definition, population, records } = metric
  const status = severity(metric)
  const reading: ComponentProps<typeof MetricValue>['reading'] = value.value === null
    ? { availability: 'unavailable', label: availabilityLabels[value.availability] }
    : { text: readingText(value.value, definition.unit, definition.precision), unit: metricUnit(definition.unit, population.grain) }
  const evaluation = status ? { severity: status, label: definition.rule.kind === 'target-only' ? 'هدف' : undefined } : undefined
  const partial = value.value !== null && value.availability === 'partial'
  const undefinedEvaluation = definition.rule.kind !== 'informational' && metric.result.evaluation.severity === 'undefined'
  return (
    <>
      <MetricValue reading={reading} evaluation={evaluation} action={records.length ? records.map(({ groupId }) => (
        <button key={groupId} type="button" disabled>
          {records.length > 1 ? `سوابق پشتیبان: ${groupLabels[groupId] ?? 'جمعیت انتخاب‌شده'}` : 'سوابق پشتیبان'}
          {' (غیرفعال)'}
        </button>
      )) : undefined} />
      {undefinedEvaluation && <p className="workflow-analysis__quality">بدون سطح هشدار</p>}
      {partial && <p className="workflow-analysis__quality">{availabilityLabels.partial}</p>}
      {value.freshness === 'stale' && <p className="workflow-analysis__quality">داده به‌روز نیست</p>}
    </>
  )
}

function metricContext(metric: StageMetric, snapshot: WorkflowSnapshot, stage: WorkflowStage, category = false) {
  const { definition: { rule, unit, precision }, result, population } = metric
  const ratio = ratioGroups(metric)
  const hasBoundsInChart = !category && !ratio
  const labelValue = (value: number) => `${readingText(value, unit, precision)} ${metricUnit(unit, population.grain) ?? ''}`.trim()
  const context: NonNullable<ComponentProps<typeof AnalyticalRow>['context']>[number][] = [
    observationWindow(population.period),
  ]
  if (result.dimension && !category) context.push({ label: 'دسته', value: dimensionLabel(result.dimension.value) })
  if (result.contributingGroupId && !ratio && result.reading.kind === 'scalar') {
    const count = measureText(population.groups[result.contributingGroupId])
    context.push({ label: 'موارد در محاسبه', value: count })
  }
  if (result.reading.kind === 'scalar' && result.reading.inputs) {
    for (const { populationId, groupId, role } of result.reading.inputs) {
      const input = snapshot.populations[populationId]
      const spend = groupId === 'spend-toman'
      const populationName = spend ? 'هزینهٔ تبلیغات به تومان' : populationLabel(input.period, input.grain)
      const label = role === 'numerator' ? 'صورت' : 'مخرج'
      context.push({ label, value: `${populationName}، ${measureText(input.groups[groupId])}` })
    }
  }
  if (rule.kind === 'threshold' && !hasBoundsInChart) {
    if (category) context.push({ label: 'هدف', value: labelValue(rule.target) })
    context.push({ label: 'آستانهٔ هشدار', value: labelValue(rule.warning) }, { label: 'آستانهٔ بحرانی', value: labelValue(rule.critical) })
  }
  if (rule.kind === 'weekday-baseline') {
    context.push({ label: 'آستانهٔ انحراف نامطلوب', value: labelValueForPercent(rule.adverseDeviationPercent, 1) })
    if (result.evaluation.baseline == null) context.push({ label: 'خط مبنا', value: 'در دسترس نیست' })
  }
  if (result.metricId === 'stage.sla' && stage.deadline.kind !== 'none') {
    context.push({ label: 'مهلت تکمیل', value: stage.deadline.kind === 'order-promise'
      ? 'طبق وعدهٔ همان سفارش' : formatDuration(stage.deadline.hours) })
  }
  if (population.coverage.status === 'partial' || population.coverage.status === 'unknown') {
    context.push({ label: 'پوشش جمعیت', value: population.coverage.status === 'partial' ? 'ناقص' : 'نامشخص' })
  }
  return context
}

function labelValueForPercent(value: number, precision: number) {
  return `${readingText(value, 'percent', precision)}٪`
}

function MetricChart({ metric, title }: { metric: StageMetric; title: string }) {
  const { definition, value, result, population } = metric
  const { rule, unit, precision } = definition
  const actual = value.value === null ? undefined : { value: value.value, text: readingText(value.value, unit, precision) }
  const ratio = ratioGroups(metric)
  if (ratio) {
    const group = ({ groupId, measure }: (typeof ratio.parts)[number]) =>
      ({ label: groupLabels[groupId] ?? 'موارد در محاسبه', value: measure.value, text: measureText(measure) })
    return <RatioBreakdown name={title} numerator={group(ratio.parts[0])} denominator={group(ratio.total)}
      remainder={ratio.parts[1] && group(ratio.parts[1])} severity={severity(metric)}
      actualPercent={actual ? { value: actual.value, text: labelValueForPercent(actual.value, precision) } : null}
      targetPercent={'target' in rule ? { value: rule.target, text: labelValueForPercent(rule.target, precision) } : undefined} />
  }
  if (rule.kind === 'informational') return null
  const reference = (amount: number) => ({ value: amount, text: readingText(amount, unit, Math.max(precision, 2)) })
  const baseline = result.evaluation.baseline
  const comparison = {
    name: title, unit: metricUnit(unit, population.grain), actual, severity: severity(metric),
    direction: definition.direction ?? 'higher-is-better' as const,
    formatAxis: (amount: number) => unit === 'percent' ? labelValueForPercent(amount, 2)
      : `${readingText(amount, 'count', 2)}${unit === 'hours' ? ' س' : ''}`,
  }
  if (rule.kind === 'threshold') return <TargetComparison {...comparison} evaluation="threshold"
    target={reference(rule.target)} warning={reference(rule.warning)} critical={reference(rule.critical)} />
  if (rule.kind === 'target-only') return <TargetComparison {...comparison} evaluation="target-only" target={reference(rule.target)} />
  return baseline == null ? null : <TargetComparison {...comparison} evaluation="reference" baseline={reference(baseline)} />
}

function MetricRowView({ metric, snapshot, stage, primary = false }: {
  metric: StageMetric; snapshot: WorkflowSnapshot; stage: WorkflowStage; primary?: boolean
}) {
  const title = metricTitle(metric, stage)
  const { rule } = metric.definition
  const hasChart = ratioGroups(metric) || rule.kind === 'threshold' || rule.kind === 'target-only' ||
    (rule.kind === 'weekday-baseline' && metric.result.evaluation.baseline != null)
  const titleSuffix = metric.result.dimension && metric.result.metricId === 'K_RSP_TICKETS_BY_CAT'
    ? ` — ${dimensionLabel(metric.result.dimension.value)}` : ''
  const context = metricContext(metric, snapshot, stage)
  if (primary) context.push({
    label: 'نوع سنجه',
    value: metric.definition.kind === 'official' ? 'شاخص رسمی' : 'سنجهٔ تکمیلی مرحله',
  })
  return (
    <AnalyticalRow heading="h4" title={title + titleSuffix} description={metricDescription(metric, stage)}
      context={context}
      visualization={hasChart ? <MetricChart metric={metric} title={title} /> : undefined}
      summary={<MetricSummary metric={metric} />} />
  )
}

function categoryKey(metric: StageMetric) {
  const { result, population } = metric
  if (!result.dimension || (result.metricId !== 'K_SAL_PAYFAIL_BY_CH' && result.metricId !== 'K_SHP_ONTIME_BY_CITY' &&
      !(result.dimension.key === 'city' && metric.relation === 'supplementary'))) return
  return JSON.stringify([result.metricId, result.dimension.key, population.period, population.scopeId])
}

function CategoryRow({ metrics, snapshot, stage }: { metrics: StageMetric[]; snapshot: WorkflowSnapshot; stage: WorkflowStage }) {
  const first = metrics[0]
  const percent = first.definition.unit === 'percent'
  const title = metricTitle(first, stage)
  const items = metrics.map((metric) => {
    const denominator = ratioGroups(metric)?.total.measure
    return {
      label: dimensionLabel(metric.result.dimension!.value), value: metric.value.value,
      text: metric.value.value !== null && percent
        ? labelValueForPercent(metric.value.value, metric.definition.precision) : measureText(metric.value),
      population: denominator && measureText(denominator),
    }
  })
  const maximum = percent ? 100 : axisRange(items.map(({ value }) => value)).max
  return (
    <AnalyticalRow heading="h4" title={percent ? title : `${title} به تفکیک شهر`} description={metricDescription(first, stage)}
      context={metricContext(first, snapshot, stage, true)}
      visualization={<CategoryBreakdown mode="independent" maximum={maximum} items={items}
        formatAxis={percent ? (amount) => labelValueForPercent(amount, 0) : undefined} />}
      summary={
        <dl className="workflow-analysis__category-status">
          {metrics.map((metric, index) => (
            <div key={metric.id}>
              <dt>{items[index].label}</dt>
              <dd><MetricSummary metric={metric} /></dd>
            </div>
          ))}
        </dl>
      } />
  )
}

function FlowRow({ flow }: { flow: NonNullable<ReturnType<typeof stageAnalytics>['flow']> }) {
  const { opening, incoming, completed, exits, closing } = flow
  const exitLabel = exits.length > 1 ? 'رهاشدن و سایر خروج‌ها'
    : exits[0].result.metricId === 'stage.cancelled' ? 'لغو پیش از تکمیل' : 'سایر خروج‌ها'
  const exitMeasures = exits.map(({ value }) => value)
  const exitTotal = exitMeasures.every(({ value }) => value !== null)
    ? exitMeasures.reduce((total, { value }) => total + (value ?? 0), 0) : null
  const exitMeasure = exitMeasures.length === 1 ? exitMeasures[0]
    : exitTotal === null || exitMeasures.some(({ availability }) => availability === 'partial')
      ? { availability: 'partial' as const, value: exitTotal }
      : { availability: 'available' as const, value: exitTotal }
  const reading = (label: string, metric: StageMetric) => ({ label, value: metric.value.value, text: measureText(metric.value) })
  return (
    <AnalyticalRow heading="h4" title="تغییر حجم کار فعال"
      description="موجودی آغاز، ورودها، تکمیل‌ها، خروج‌ها و موجودی پایان روز."
      context={[observationWindow(incoming.population.period)]}
      visualization={<FlowBalance opening={reading('موجودی آغاز', opening)} incoming={reading('ورود به مرحله', incoming)}
        completed={reading('تکمیل مرحله', completed)}
        otherExits={{ label: exitLabel, value: exitTotal, text: measureText(exitMeasure) }}
        closing={reading('موجودی پایان', closing)} unit={metricUnit('count', closing.population.grain)} />}
      summary={<MetricSummary metric={closing} />} />
  )
}

function PaymentFailureOutcomes({ snapshot, stage }: { snapshot: WorkflowSnapshot; stage: WorkflowStage }) {
  const row = stage.rows.find(({ resultId }) => snapshot.results[resultId].metricId === 'K_SAL_PAYFAIL')
  if (!row) return null
  const population = snapshot.populations[snapshot.results[row.resultId].populationId]
  const groups = population.groups
  const total = groups['failed-attempt']
  const codes = ['failed-then-paid', 'cancelled-unpaid', 'continuation-unverified', 'other-observed-payment']
  if (!total || !codes.some((code) => groups[code])) return null
  return (
    <AnalyticalRow heading="h4" title="نتیجهٔ سفارش‌های دارای رخداد پرداخت ناموفق"
      description="وضعیت مشاهده‌شده برای سفارش‌های ثبت‌شده با دست‌کم یک رخداد پرداخت ناموفق."
      context={[observationWindow(population.period)]}
      visualization={<CategoryBreakdown mode="parts" total={total.value ?? 0}
        items={codes.filter((code) => groups[code]).map((code) => ({
          label: groupLabels[code], value: groups[code].value, text: measureText(groups[code]),
        }))} />}
      summary={<MetricValue reading={total.value === null ? { availability: 'unavailable', label: availabilityLabels[total.availability] }
        : { text: measureText(total), unit: metricUnit('count', population.grain) }} />} />
  )
}

export function WorkflowAnalyticalRows({ snapshot, workflowId, stage, section }: {
  snapshot: WorkflowSnapshot; workflowId: WorkflowId; stage: WorkflowStage; section: 'primary' | 'supplementary'
}) {
  const { metrics, flow, partition } = stageAnalytics(snapshot, workflowId, stage, section)
  const rows = metrics.filter(({ relation }) => relation !== 'contextual')
  const context = metrics.filter(({ relation }) => relation === 'contextual')
  const groups = new Map<string, StageMetric[]>()
  for (const metric of rows) {
    const key = categoryKey(metric) ?? metric.id
    const group = groups.get(key)
    if (group) group.push(metric)
    else groups.set(key, [metric])
  }
  if (section === 'primary' && metrics.length === 0) {
    return <p className="workflow-analysis__notice">سنجه‌های اصلی مرحله در دسترس نیستند.</p>
  }
  return (
    <>
      <AnalyticalRows>
        {flow && <FlowRow flow={flow} />}
        {section === 'supplementary' && stage.id === 'WF1.1' && <PaymentFailureOutcomes snapshot={snapshot} stage={stage} />}
        {Array.from(groups, ([key, group]) => categoryKey(group[0])
          ? <CategoryRow key={key} metrics={group} snapshot={snapshot} stage={stage} />
          : <MetricRowView key={key} metric={group[0]} snapshot={snapshot} stage={stage} primary={section === 'primary'} />)}
        {partition && (
          <AnalyticalRow heading="h4" title="نتیجهٔ فرصت‌های بسته‌شده"
            description="برد و باختِ معتبر در جمعیت فرصت‌های بسته‌شدهٔ روز."
            context={metricContext(partition.total, snapshot, stage)}
            visualization={<CategoryBreakdown mode="parts" total={partition.total.value.value ?? 0}
              items={partition.parts.map((metric) => ({
                label: metric.definition.label, value: metric.value.value, text: measureText(metric.value),
              }))} />}
            summary={<MetricSummary metric={partition.total} />} />
        )}
      </AnalyticalRows>
      {context.length > 0 && (
        <section className="workflow-analysis__context">
          <h4>شاخص‌های رسمی زمینه‌ای</h4>
          <AnalyticalRows>
            {context.map((metric) => <MetricRowView key={metric.id} metric={metric} snapshot={snapshot} stage={stage} />)}
          </AnalyticalRows>
        </section>
      )}
    </>
  )
}
