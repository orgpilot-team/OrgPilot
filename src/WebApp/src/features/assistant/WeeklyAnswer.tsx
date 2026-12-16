import { memo } from 'react'
import { Typography } from 'antd'
import type { QuestionStatusView } from '../../shared/api/account-contract'
import { KpiCard } from '../../shared/design-system/patterns/kpi/KpiCard'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { ProductCharts, exactPersian } from '../../shared/visualization/charts/ProductCharts'
import type { MessageBlock } from './ConversationTranscript'

type Day = { date: string; value: string; met: boolean | null; source: string }
type Metric = {
  label: string; measure: string; receipt: string; definition: string; scope: string; unit: string
  target: string | null; direction: number | null; successes: number | null; days: Day[]
}
type Review = { tool: string; metrics: Metric[] }
const names: Record<string, string> = {
  ORG: 'سازمان', U_SUP: 'واحد پشتیبانی', T_RSP: 'تیم پاسخ‌گویی', T_CMP: 'تیم شکایات',
}
const dayLabel = new Intl.DateTimeFormat('fa-IR', { calendar: 'persian', timeZone: 'UTC', month: 'numeric', day: 'numeric' })
const unit = (m: Metric) => m.unit === '%' ? 'درصد' : m.unit
const target = (m: Metric) => m.target === null ? '—' :
  [m.direction === 1 ? 'حداقل' : 'حداکثر', exactPersian(m.target), unit(m)].join(' ')

export function weeklyBlocks(answer: QuestionStatusView['answer']): MessageBlock[] | undefined {
  if (!answer?.definition_used_fa?.startsWith('{"tool":')) return
  const [title, period, ...lines] = answer.answer_fa.split('\n')
  return [{ kind: 'heading', text: title }, { kind: 'paragraph', text: period },
    { kind: 'paragraph', text: [{ strong: lines[0] }] },
    ...lines.slice(1).map(text => ({ kind: 'paragraph' as const, text }))]
}

function WeeklyTable({ metric: m }: { metric: Metric }) {
  return <section>
    <h4>{m.label}{!m.label.startsWith(names[m.scope]) && ' · ' + names[m.scope]}</h4>
    <div className="didrah-scrollbar" tabIndex={0} role="region" aria-label={m.label}>
      <table>
        <thead><tr><th>تاریخ</th><th>مقدار ({unit(m)})</th><th>هدف</th><th>وضعیت</th></tr></thead>
        <tbody>{m.days.map(d => <tr key={d.date} data-missed={d.met === false}>
          <th scope="row"><time dateTime={d.date}>{fullDate(d.date)}</time></th>
          <td><bdi dir="ltr">{exactPersian(d.value)}</bdi></td><td>{target(m)}</td>
          <td>{d.met === null ? '—' : d.met ? 'محقق شد' : 'خارج از هدف'}</td>
        </tr>)}</tbody>
      </table>
    </div>
    <div>شناسهٔ پرس‌وجو <Typography.Text dir="ltr" copyable>{m.receipt}</Typography.Text></div>
    <details><summary>جزئیات فنی شاخص و منابع روزانه</summary>
      <bdi dir="ltr">{m.measure} · {m.definition}</bdi>
      {m.days.map(d => <div key={d.date}><bdi dir="ltr">{d.date} · {d.source}</bdi></div>)}
    </details>
  </section>
}

export const WeeklyAnswer = memo(function WeeklyAnswer({ status }: { status: QuestionStatusView }) {
  const answer = status.answer!
  let review: Review
  try {
    review = JSON.parse(answer.definition_used_fa!)
    if (!Array.isArray(review.metrics) || !review.metrics.every(m => typeof m.label === 'string' &&
      Array.isArray(m.days) && m.days.every(d => typeof d.value === 'string' && Number.isFinite(Date.parse(d.date))) &&
      (m.target === null || typeof m.target === 'string'))) return null
  } catch { return null }
  const overview = review.tool === 'overview' || review.tool === 'gap'
  return <div className="didrah-weekly">
    {overview && <div className="didrah-weekly-kpis">{review.metrics.map(m =>
      <KpiCard key={m.measure} title={m.label} unit="روز موفق از کل روزها"
        value={{ kind: 'available', text: exactPersian([m.successes, m.days.length].join(' / ')) }}
        comparison={{ variant: 'informational', context: target(m) }} />)}</div>}
    <div className="didrah-weekly-charts">{status.presentation?.charts.map(chart => {
      const metric = review.metrics.find(m => m.measure === chart.measureRef)
      if (!metric || !chart.series[0]?.points.every((p, i) => p.lineage.queryId === metric.receipt &&
        p.categoryId === metric.days[i]?.date && p.value === metric.days[i]?.value)) return null
      return <ProductCharts key={chart.chartId} charts={[chart]} unavailable={[]} requireExactPlot
        presentation={{ kind: 'luminous-line', interpolation: 'linear', fill: 'none', showEvidence: false,
          categoryAxis: 'right-to-left', revealDirection: 'right-to-left',
          missedCategories: metric.days.filter(d => d.met === false).map(d => d.date),
          formatCategory: ({ id }) => dayLabel.format(new Date(id)), formatPointDate: p => fullDate(p.categoryId) }} />
    })}</div>
    <details><summary>شواهد و شناسهٔ پرس‌وجوها</summary>
      {review.metrics.map(m => <WeeklyTable key={m.measure} metric={m} />)}
    </details>
    <details><summary>داده‌های فنی آخرین روز · جدا از تحلیل هفتگی</summary>
      <pre dir="ltr">{JSON.stringify(answer.rows, null, 2)}</pre>
    </details>
  </div>
})
