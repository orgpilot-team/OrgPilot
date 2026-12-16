import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { stages } from './weekly'
import type { Decision } from './weekly'
import './review.css'

const fa = (n: number | string) => Number(n).toLocaleString('fa-IR')
const results = {
  improved: 'بهبود · معیار موفقیت محقق شد',
  worse: 'افت عملکرد · معیار موفقیت محقق نشد',
  unchanged: 'بدون تغییر در تعداد روزهای ناموفق · معیار محقق نشد',
  pending: 'در انتظار تکمیل داده‌های هفتهٔ بعد',
}

export function WeeklyEffect({ item }: { item: Decision }) {
  const { entry, progress, outcome, metric } = item
  const last = progress?.at(-1)
  const complete = outcome && outcome.result !== 'pending'
  const baseline = metric.days.filter(day => !day.met).length
  function week(label: string, misses: number, from: string, through: string) {
    return <section>
      <strong>{label} · {fa(misses)} روز از ۷ روز خارج از هدف</strong>
      <div className="week-scale" aria-hidden="true">
        {Array.from({ length: 7 }, (_, i) => <i key={i} data-filled={i < misses} />)}
      </div>
      <small>{fullDate(from)} تا {fullDate(through)}</small>
    </section>
  }
  return <article className="weekly-effect" dir="rtl">
    <div className="effect-heading">
      <strong>کاهش زمان پاسخ اول · {fullDate(entry.decisionDay)}</strong>
      <b data-result={outcome?.result}>{outcome ? results[outcome.result] : 'در انتظار گزارش اجرا'}</b>
    </div>
    <p>{item.action}</p>
    <small>مدیر پشتیبانی · {last ? stages[last.stage] : entry.startedAt ? stages.reviewing : 'واگذارشده'} · مهلت {fullDate(entry.proposedDue)}</small>
    <p>{item.criterion}</p>
    {complete && <div className="effect-weeks">
      {week('مبنا', baseline, metric.days[0].date, metric.days[6].date)}
      {week('پس از گزارش اجرا', outcome.misses, outcome.start, outcome.end)}
    </div>}
    {outcome && !complete && <small>بازهٔ سنجش {fullDate(outcome.start)} تا {fullDate(outcome.end)} · داده تا {fullDate(outcome.cutoff)}</small>}
    {!!progress?.length && <details><summary>گزارش‌های مدیر پشتیبانی</summary>
      {progress.map(p => <p key={p.stage}>{fullDate(p.day)} · {stages[p.stage]} · {p.report}</p>)}
    </details>}
    <details><summary>میانهٔ روزانهٔ پاسخ اول · هدف حداکثر {fa(metric.target)} ساعت</summary>
      <div className="effect-weeks">
        {[metric.days, outcome?.points].map((days, index) => days?.length ? <section key={index}>
          <strong>{index ? 'پس از گزارش اجرا' : 'مبنا'}</strong>
          {days.map(day => <div className="effect-day" key={day.date}>
            <time>{fullDate(day.date)}</time><span>{fa(day.value)} ساعت · {day.met ? 'در هدف' : 'خارج از هدف'}</span>
          </div>)}
        </section> : null)}
      </div>
    </details>
    {complete && <small>داده تا {fullDate(outcome.cutoff)} · تغییر شاخص به‌تنهایی اثر تصمیم را ثابت نمی‌کند.</small>}
  </article>
}
