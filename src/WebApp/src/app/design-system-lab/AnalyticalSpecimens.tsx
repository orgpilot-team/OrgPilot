import { Button } from 'antd'
import { formatDuration } from '../../shared/design-system/format/format-duration'
import { AnalyticalRow, AnalyticalRows } from '../../shared/design-system/patterns/analytical/AnalyticalRow'
import { MetricValue } from '../../shared/design-system/patterns/analytical/MetricValue'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { CategoryBreakdown } from '../../shared/visualization/analytical/CategoryBreakdown'
import { FlowBalance } from '../../shared/visualization/analytical/FlowBalance'
import { RatioBreakdown } from '../../shared/visualization/analytical/RatioBreakdown'
import { TargetComparison } from '../../shared/visualization/analytical/TargetComparison'
import { analyticalDisplayScenario, warehouseDay70 } from './analytical-specimen-data'
import './analytical-specimens.css'

const number = new Intl.NumberFormat('fa-IR', { maximumFractionDigits: 2 })
const percentage = new Intl.NumberFormat('fa-IR', { style: 'percent', maximumFractionDigits: 2 })
const official = 'وضعیت شاخص رسمی'

function duration(value: number) {
  return formatDuration(value) ?? 'در دسترس نیست'
}

function hoursReading(value: number) {
  return { value, text: duration(value) }
}

function countReading(value: number) {
  return { value, text: number.format(value) }
}

function percentReading(value: number) {
  return { value, text: formatPercent(value) }
}

function formatPercent(value: number) {
  return percentage.format(value / 100)
}

function labeledCount(label: string, value: number) {
  return { label, ...countReading(value) }
}

function WarehousePickingSpecimens() {
  const { pickingMedian, timelyPicking, backlog, flow } = warehouseDay70
  const timely = labeledCount('آماده‌سازی تا ۱۲ ساعت', timelyPicking.timely)
  const eligible = labeledCount('کل آماده‌سازی‌های مشمول', timelyPicking.total)

  return (
    <section className="lab-analytical-specimens" aria-labelledby="lab-analytical-warehouse">
      <header className="lab-analytical-intro">
        <h3 id="lab-analytical-warehouse">آماده‌سازی سفارش در انبار</h3>
        <dl className="lab-analytical-snapshot">
          <div><dt>تاریخ مرجع</dt><dd>{fullDate(warehouseDay70.referenceDate)}، روز ۷۰</dd></div>
          <div><dt>دسترسی به داده</dt><dd>{fullDate(warehouseDay70.availableDate)}، تحویل روز ۷۱</dd></div>
        </dl>
        <details>
          <summary>شناسهٔ نسخهٔ اولیهٔ داده</summary>
          <code dir="ltr">{warehouseDay70.snapshotId}</code>
        </details>
        <p>دکمهٔ مشاهدهٔ سفارش‌ها در این نمونه غیرفعال است.</p>
      </header>
      <AnalyticalRows>
        <AnalyticalRow
          heading="h4"
          title="زمان آماده‌سازی سفارش در انبار"
          description="میانهٔ زمان از پرداخت موفق تا آماده‌سازی، برای سفارش‌هایی که آماده‌سازی آن‌ها در روز مرجع تکمیل شد."
          visualization={(
            <TargetComparison
              name="زمان آماده‌سازی سفارش در انبار"
              actual={hoursReading(pickingMedian.value)}
              target={hoursReading(pickingMedian.target)}
              warning={hoursReading(pickingMedian.warning)}
              critical={hoursReading(pickingMedian.critical)}
              severity={pickingMedian.severity}
              direction="lower-is-better"
              evaluation="threshold"
              formatAxis={duration}
            />
          )}
          summary={(
            <MetricValue
              reading={hoursReading(pickingMedian.value)}
              evaluation={{ severity: pickingMedian.severity, label: official }}
              targetDeviation={`${duration(pickingMedian.deviation)} بیشتر از هدف`}
            />
          )}
        />
        <AnalyticalRow
          heading="h4"
          title="سفارش‌های آماده‌شده به‌موقع"
          description="سهم سفارش‌هایی که حداکثر ۱۲ ساعت پس از پرداخت موفق آماده شدند، از میان سفارش‌های مشمولی که در روز مرجع آماده شدند."
          visualization={(
            <RatioBreakdown
              name="سفارش‌های آماده‌شده به‌موقع"
              numerator={timely}
              remainder={labeledCount('آماده‌سازی با تأخیر', timelyPicking.late)}
              denominator={eligible}
              actualPercent={percentReading(timelyPicking.rate)}
              targetPercent={percentReading(timelyPicking.target)}
              severity={timelyPicking.severity}
            />
          )}
          summary={(
            <MetricValue
              reading={percentReading(timelyPicking.rate)}
              evaluation={{ severity: timelyPicking.severity, label: official }}
              targetDeviation={`${number.format(timelyPicking.deviation)} واحد درصد کمتر از هدف`}
            />
          )}
        />
        <AnalyticalRow
          heading="h4"
          title="سفارش‌های در انتظار آماده‌سازی"
          description="سفارش‌های پرداخت‌شده‌ای که در زمان مشاهده همچنان در صف آماده‌سازی انبار بودند."
          context={[{
            label: 'زمان مشاهده',
            value: <>ساعت <bdi dir="ltr">{backlog.observedAt.replace(/\d/g, (digit) => number.format(Number(digit)))}</bdi> روز مرجع به وقت تهران</>,
          }]}
          visualization={(
            <TargetComparison
              name="سفارش‌های در انتظار آماده‌سازی"
              unit="سفارش"
              actual={countReading(backlog.value)}
              target={countReading(backlog.target)}
              warning={countReading(backlog.warning)}
              critical={countReading(backlog.critical)}
              direction="lower-is-better"
              evaluation="threshold"
              severity={backlog.severity}
            />
          )}
          summary={(
            <MetricValue
              reading={{ ...countReading(backlog.value), unit: 'سفارش' }}
              evaluation={{ severity: backlog.severity, label: official }}
              targetDeviation={`${number.format(backlog.deviation)} سفارش بیشتر از هدف`}
            />
          )}
        />
        <AnalyticalRow
          heading="h4"
          title="سفارش‌های دارای تأخیر در آماده‌سازی"
          description="سفارش‌هایی که در روز مرجع آماده شدند و از پرداخت موفق تا آماده‌سازی آن‌ها بیش از ۱۲ ساعت گذشت."
          summary={(
            <MetricValue
              reading={{ ...countReading(timelyPicking.late), unit: 'سفارش' }}
              action={<Button disabled>مشاهدهٔ سفارش‌های دارای تأخیر</Button>}
            />
          )}
        />
        <AnalyticalRow
          heading="h4"
          title="تغییر حجم سفارش‌های در انتظار"
          description="تغییر تعداد سفارش‌های صف از آغاز تا پایان روز مرجع، با تفکیک ورود، تکمیل آماده‌سازی و لغو پیش از آماده‌سازی."
          visualization={(
            <FlowBalance
              unit="سفارش"
              opening={labeledCount('آغاز روز', flow.opening)}
              incoming={labeledCount('ورود', flow.incoming)}
              completed={labeledCount('تکمیل', flow.completed)}
              otherExits={labeledCount('لغو', flow.otherExits)}
              closing={labeledCount('پایان روز', flow.closing)}
            />
          )}
          summary={<MetricValue reading={{ text: number.format(Math.abs(flow.change)), unit: 'سفارش کمتر' }} />}
        />
      </AnalyticalRows>
    </section>
  )
}

function AdditionalSpecimens() {
  const { supplementaryMedian, timelyPicking, failureRate, overdueAtClosing, complaintMedian } = warehouseDay70
  const { sla, inspectionMedian } = analyticalDisplayScenario

  return (
    <>
      <section className="lab-analytical-specimens" aria-labelledby="lab-analytical-comparisons">
        <h3 id="lab-analytical-comparisons">مقایسه‌ها و مقادیر روز ۷۰</h3>
        <AnalyticalRows>
          <AnalyticalRow
            heading="h4"
            title="میانهٔ زمان آماده‌سازی با هدف مرحله"
            description="سنجهٔ تکمیلی زمان از پرداخت موفق تا آماده‌سازی، برای سفارش‌های تکمیل‌شدهٔ روز مرجع."
            visualization={(
              <TargetComparison
                name="میانهٔ زمان آماده‌سازی با هدف مرحله"
                actual={hoursReading(supplementaryMedian.value)}
                target={hoursReading(supplementaryMedian.target)}
                direction="lower-is-better"
                evaluation="target-only"
                severity={supplementaryMedian.severity}
                formatAxis={duration}
              />
            )}
            summary={(
              <MetricValue
                reading={hoursReading(supplementaryMedian.value)}
                evaluation={{ severity: supplementaryMedian.severity, label: 'ارزیابی نسبت به هدف' }}
                targetDeviation={`${duration(supplementaryMedian.deviation)} بیشتر از هدف مرحله`}
              />
            )}
          />
          <AnalyticalRow
            heading="h4"
            title="ترکیب سفارش‌های آماده‌شده"
            description="تقسیم سفارش‌های مشمولِ آماده‌شده در روز مرجع بر اساس مهلت ۱۲ ساعته پس از پرداخت موفق."
            visualization={(
              <CategoryBreakdown
                mode="parts"
                total={timelyPicking.total}
                items={[labeledCount('به‌موقع', timelyPicking.timely), labeledCount('با تأخیر', timelyPicking.late)]}
              />
            )}
            summary={<MetricValue reading={{ ...countReading(timelyPicking.total), unit: 'سفارش مشمول' }} />}
          />
          <AnalyticalRow
            heading="h4"
            title="نرخ شکست پرداخت به تفکیک کانال"
            description="سهم سفارش‌های دارای حداقل یک تلاش پرداخت ناموفق از سفارش‌هایی که در همان کانال و در روز مرجع ثبت شدند."
            visualization={(
              <CategoryBreakdown
                mode="independent"
                maximum={10}
                formatAxis={formatPercent}
                items={[
                  { label: 'اپلیکیشن', ...percentReading(failureRate.app), population: `${number.format(failureRate.appOrders)} سفارش` },
                  { label: 'وب', ...percentReading(failureRate.web), population: `${number.format(failureRate.webOrders)} سفارش` },
                ]}
              />
            )}
            summary={(
              <MetricValue
                reading={{ ...percentReading(failureRate.overall.value), unit: 'در کل سفارش‌ها' }}
                evaluation={{ severity: failureRate.overall.severity, label: official }}
                targetDeviation={`${number.format(failureRate.overall.deviation)} واحد درصد کمتر از هدف`}
              />
            )}
          />
          <AnalyticalRow
            heading="h4"
            title="سفارش‌های معوق در پایان روز"
            description="سفارش‌هایی که در پایان روز مرجع هنوز در صف آماده‌سازی بودند و مهلت ۱۲ ساعتهٔ آن‌ها گذشته بود."
            summary={<MetricValue reading={{ ...countReading(overdueAtClosing), unit: 'سفارش' }} />}
          />
          <AnalyticalRow
            heading="h4"
            title="زمان رسیدگی به شکایت یا مرجوعی"
            description="میانهٔ زمان از ثبت پرونده تا ثبت حل، برای شکایت‌ها و مرجوعی‌هایی که تیم رسیدگی در روز مرجع حل کرد."
            summary={(
              <MetricValue
                reading={hoursReading(complaintMedian.value)}
                evaluation={{ severity: complaintMedian.severity, label: official }}
                targetDeviation={`${duration(complaintMedian.deviation)} بیشتر از هدف`}
              />
            )}
          />
        </AnalyticalRows>
      </section>
      <section className="lab-analytical-specimens" aria-labelledby="lab-analytical-scenarios">
        <h3 id="lab-analytical-scenarios">سناریوی نمایشی با دادهٔ ساختگی</h3>
        <AnalyticalRows>
          <AnalyticalRow
            heading="h4"
            title="سفارش‌های آماده‌شده به‌موقع"
            description="سهم سفارش‌های آماده‌شده تا ۱۲ ساعت بعد از پرداخت موفق، از میان سفارش‌های مشمول در روز نمونه."
            visualization={(
              <TargetComparison
                name="سفارش‌های آماده‌شده به‌موقع"
                actual={percentReading(sla.value)}
                target={percentReading(sla.target)}
                warning={percentReading(sla.warning)}
                critical={percentReading(sla.critical)}
                direction="higher-is-better"
                evaluation="threshold"
                severity={sla.severity}
                formatAxis={formatPercent}
              />
            )}
            summary={(
              <MetricValue
                reading={percentReading(sla.value)}
                evaluation={{ severity: sla.severity, label: official }}
                targetDeviation={`${number.format(sla.deviation)} واحد درصد کمتر از هدف`}
              />
            )}
          />
          <AnalyticalRow
            heading="h4"
            title="زمان بازرسی مرجوعی"
            description="میانهٔ زمان از نخستین پاسخ تا بازرسی، برای پرونده‌های مرجوعی یا معیوب که در روز نمونه بازرسی شدند."
            summary={(
              <MetricValue reading={inspectionMedian} evaluation={{ severity: inspectionMedian.severity, label: official }} />
            )}
          />
        </AnalyticalRows>
      </section>
    </>
  )
}

export function AnalyticalSpecimens() {
  return (
    <>
      <WarehousePickingSpecimens />
      <AdditionalSpecimens />
    </>
  )
}
