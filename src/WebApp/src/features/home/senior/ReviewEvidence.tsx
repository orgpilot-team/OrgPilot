import { fullDate } from '../../../shared/design-system/patterns/reference-date-format'
import { formatHomeNumber as fa } from '../home-format'
import type { HealthReview, HomeReview, ReviewMetric } from './home-api'
import './review-evidence.css'

function Metric({ metric: m, scope }: { metric: ReviewMetric; scope?: string }) {
  const unit = m.unit === '%' ? '٪' : ' ' + m.unit
  return <details className={scope ? "priority-issue" : undefined} data-grade={m.grade}>
    <summary>
      <span>{scope && <small>{scope} · {m.grade === "critical" ? "بحرانی" : m.grade === "warning" ? "هشدار" : "نیازمند بررسی"}</small>}<span>{m.label}</span></span>
      <b>{m.weekDays ? fa(m.misses) + ' از ' + fa(m.weekDays) + ' روز خارج از هدف' : 'بدون دادهٔ هفتگی'}</b>
    </summary>
    <p>هدف {m.direction === 1 ? 'حداقل' : 'حداکثر'} {fa(m.target)}{unit} · روز مرجع {m.latest === null ? 'ناموجود' :
      fa(m.latest) + unit + (m.points.at(-1)?.met ? ' · در محدودهٔ هدف' : ' · خارج از هدف')}</p>
    <p>آستانهٔ هشدار {fa(m.warn)}{unit} · آستانهٔ بحران {fa(m.crit)}{unit}</p>
    <ul>{m.points.map(day => <li key={day.date} data-miss={!day.met}>
      <time dateTime={day.date}>{fullDate(day.date)}</time>
      <strong>{fa(day.value)}{unit}</strong>
      <span>{day.met ? 'محقق شد' : 'خارج از هدف'}</span>
    </li>)}</ul>
    <small><bdi>{m.id}</bdi> · فقط روزهای دارای داده نمایش داده می‌شوند.</small>
  </details>
}

export function MetricRows({ review }: { review: HealthReview }) {
  return <div className="home-evidence">
    <strong>هفتهٔ کامل · {fullDate(review.from)} تا {fullDate(review.through)}</strong>
    {review.metrics?.map(metric => <Metric key={metric.id} metric={metric} />)}
  </div>
}

export function ReviewEvidence({ data }: { data: HomeReview }) {
  const period = data.nodes[0]?.review
  const metrics = data.nodes.flatMap(node => (node.review.metrics ?? []).filter(m => m.misses >= 4 ||
    m.grade === 'warning' || m.grade === 'critical').map(metric => ({ metric, scope: node.displayName ?? node.id })))
    .sort((a,b) => Number(b.metric.grade === 'critical') - Number(a.metric.grade === 'critical') ||
      b.metric.misses - a.metric.misses)
  if (!period) return null
  return <div className="home-evidence">
    {metrics.length > 0 && <><h3>یافته‌های تحلیلی</h3>
    <p>هفتهٔ کامل از {fullDate(period.from)} تا {fullDate(period.through)} · روز مرجع {fullDate(data.cutoff!)}</p>
    <div className="priority-grid">
    {metrics.slice(0,5).map(({ metric, scope }) => <Metric key={metric.id} metric={metric} scope={scope} />)}
    </div>
    {metrics.length > 5 && <details><summary>مشاهدهٔ {fa(metrics.length-5)} شاخص دیگر</summary>
      <div className="priority-grid">{metrics.slice(5).map(({ metric, scope }) => <Metric key={metric.id} metric={metric} scope={scope} />)}</div>
    </details>}
    </>}
    {data.retained?.items.map(item => <article key={item.id}>
      <strong>سیگنال باز · در گزارش دوباره اعلام نشده است</strong>
      <p>{data.nodes.find(n => n.id === item.scopeId)?.displayName ?? item.scopeId} · {item.title}
        {item.reading != null && <> · {Number(item.reading).toLocaleString('fa-IR', { maximumFractionDigits: 2 })} {item.unit}</>}</p>
    </article>)}

  </div>
}
