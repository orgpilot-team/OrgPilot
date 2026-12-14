import type { ChartSpec } from '../../shared/api/account-contract'
import type { PublishedReport } from '../../shared/api/published-report-api'
import { fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { ProductCharts } from '../../shared/visualization/charts/ProductCharts'
import { confidenceLabel, publicationDate, publishedValue, versionLabel } from './report-format'

type Content = PublishedReport['view']['presentation']['content']
type Finding = Content['items'][number]
type Metric = Content['numbers'][number]
type Issue = Content['data_issues'][number]

const findingStatus: Record<Finding['status'], string> = { new: 'جدید', ongoing: 'در جریان', escalated: 'ارجاع‌شده' }
const issueSource: Record<NonNullable<Issue['source']>, string> = {
  orders: 'سفارش‌ها', tickets: 'تیکت‌ها', crm: 'مدیریت ارتباط با مشتری', tasks: 'وظایف',
  marketing: 'بازاریابی', sessions: 'نشست‌های وب', availability: 'دسترس‌پذیری کارکنان',
}
const issueType: Record<NonNullable<Issue['type']>, string> = {
  missing: 'دادهٔ ناقص', late_arrival: 'دریافت دیرهنگام', duplicate: 'دادهٔ تکراری', schema_change: 'تغییر ساختار داده',
  late_correction: 'اصلاح دیرهنگام', other: 'محدودیت داده',
}
const integer = new Intl.NumberFormat('fa-IR')

function chartCategory(category: ChartSpec['categories'][number]) {
  return category.labelFa === category.id && /^\d{4}-\d{2}-\d{2}$/.test(category.id) &&
    Number.isFinite(Date.parse(category.id)) ? fullDate(category.id) : category.labelFa
}

export function MorningReport({ report, date }: { report: PublishedReport; date: string }) {
  const { version, presentation: { content, charts, unavailableCharts } } = report.view
  const chartsByFinding = new Map<Finding, ChartSpec[]>()
  const indicatorCharts: ChartSpec[] = []
  for (const chart of charts) {
    const finding = content.items.find(item => item.kpi_id === chart.measureRef &&
      item.entity_id === chart.scopeRef && item.dim === '')
    if (finding) {
      const related = chartsByFinding.get(finding) ?? []
      related.push(chart)
      chartsByFinding.set(finding, related)
    } else indicatorCharts.push(chart)
  }

  const prose = content.text_fa.trim()
  return <article className="didrah-morning-report" aria-labelledby="didrah-morning-report-title">
    <header className="didrah-morning-report__section didrah-morning-report__opening">
      <h2 id="didrah-morning-report-title">گزارش صبحگاهی <time dateTime={date}>{fullDate(date)}</time></h2>
      <dl className="didrah-morning-report__meta">
        <div><dt>نسخهٔ گزارش</dt><dd>{versionLabel(version.versionKind)}</dd></div>
        <div><dt>زمان انتشار</dt><dd><time dateTime={version.publishedAt}>{publicationDate(version.publishedAt)}</time></dd></div>
        <div><dt>داده‌ها تا</dt><dd><time dateTime={version.dataThrough}>{fullDate(version.dataThrough)}</time></dd></div>
      </dl>
      {version.restatementReason && <p className="didrah-morning-report__reason">
        <strong>علت اصلاح</strong> {version.restatementReason}
      </p>}
    </header>

    {prose && <section className="didrah-morning-report__section" aria-labelledby="didrah-report-summary">
      <h3 id="didrah-report-summary">خلاصهٔ مدیریتی و سلامت حوزه</h3>
      <div className="didrah-morning-report__prose">{prose}</div>
    </section>}

    <section className="didrah-morning-report__section" aria-labelledby="didrah-report-findings">
      <h3 id="didrah-report-findings">یافته‌های مهم</h3>
      {content.items.length === 0 ? <p className="didrah-morning-report__muted">یافته‌ای در این گزارش ثبت نشده است.</p> :
        <ol className="didrah-morning-report__findings" role="list">
          {content.items.map(item => <li key={item.item_id}>
            <FindingSection finding={item} exactValues={report.exactValues} charts={chartsByFinding.get(item) ?? []}
              metrics={content.numbers} />
          </li>)}
        </ol>}
    </section>

    {(content.numbers.length > 0 || indicatorCharts.length > 0 || unavailableCharts.length > 0) &&
      <section className="didrah-morning-report__section" aria-labelledby="didrah-report-indicators">
        <h3 id="didrah-report-indicators">شاخص‌ها و شواهد گزارش</h3>
        <div className="didrah-morning-report__analysis" data-with-chart={indicatorCharts.length > 0 && content.numbers.length > 0}>
          {content.numbers.length > 0 && <EvidenceTable caption="مقادیر و مراجع ثبت‌شده برای شاخص‌ها" metrics={content.numbers}
            exactValues={report.exactValues} charts={charts} />}
          {(indicatorCharts.length > 0 || unavailableCharts.length > 0) && <div className="didrah-morning-report__charts">
            <ProductCharts charts={indicatorCharts} unavailable={unavailableCharts} requireExactPlot formatCategory={chartCategory} />
          </div>}
        </div>
      </section>}

    <section className="didrah-morning-report__section" aria-labelledby="didrah-report-data-quality">
      <h3 id="didrah-report-data-quality">کیفیت داده</h3>
      {content.data_issues.length === 0 ? <p className="didrah-morning-report__muted">مسئله‌ای دربارهٔ کیفیت داده ثبت نشده است.</p> :
        <ul className="didrah-morning-report__issues">
          {content.data_issues.map((issue, index) => <li key={index}>
            <strong>{issue.type ? issueType[issue.type] : 'مسئلهٔ کیفیت داده'}</strong>
            {issue.source && <> · {issueSource[issue.source]}</>}
            {issue.data_day !== undefined && <> · روز دادهٔ {integer.format(issue.data_day)}</>}
            {issue.detail_fa && <p>{issue.detail_fa}</p>}
          </li>)}
        </ul>}
    </section>
  </article>
}

function FindingSection({ finding, charts, exactValues, metrics }: {
  finding: Finding; charts: readonly ChartSpec[]; exactValues: PublishedReport['exactValues']; metrics: readonly Metric[]
}) {
  const evidence = finding.evidence ?? []
  const publishedMetric = metrics.find(metric => metric.kpi_id === finding.kpi_id && metric.entity_id === finding.entity_id &&
    metric.dim === finding.dim && metric.kpi_date === finding.kpi_date && metric.query_id)
  return <div className="didrah-morning-report__analysis" data-with-chart={charts.length > 0}>
    <div>
      <div className="didrah-morning-report__finding-title">
        <h4>{finding.title_fa || charts[0]?.titleFa || 'یافتهٔ گزارش'}</h4>
        <span className="didrah-morning-report__status" data-status={finding.status}>{findingStatus[finding.status]}</span>
      </div>
      <dl className="didrah-morning-report__meta">
        {finding.kpi_id && <div><dt>شاخص</dt><dd><bdi>{finding.kpi_id}</bdi></dd></div>}
        <div><dt>تاریخ مشاهده</dt><dd><time dateTime={finding.kpi_date}>{fullDate(finding.kpi_date)}</time></dd></div>
        <div><dt>مقدار</dt><dd><Value reading={finding} exactValues={exactValues} /></dd></div>
        {finding.dim && <div><dt>تفکیک</dt><dd><bdi>{finding.dim}</bdi></dd></div>}
      </dl>
      {finding.escalation_history_fa && <p>{finding.escalation_history_fa}</p>}
      {finding.causes.length > 0 && <div className="didrah-morning-report__causes">
        <h5>علت‌های محتمل</h5>
        <ul>{finding.causes.map((cause, index) => <li key={index}>
          {cause.text_fa}
          {cause.confidence !== undefined && <span className="didrah-morning-report__confidence">
            میزان اطمینان {confidenceLabel(cause.confidence)}
          </span>}
        </li>)}</ul>
      </div>}
      {evidence.length > 0 ? <EvidenceTable caption="شواهد یافته" metrics={evidence} exactValues={exactValues} charts={charts} />
        : publishedMetric && <p className="didrah-morning-report__muted">
          مرجع شواهد <bdi>{publishedMetric.query_id}</bdi>
        </p>}
    </div>
    {charts.length > 0 && <div className="didrah-morning-report__charts">
      <ProductCharts charts={charts} unavailable={[]} requireExactPlot formatCategory={chartCategory} />
    </div>}
  </div>
}

function Value({ reading, exactValues }: { reading: { value: number | null }; exactValues: PublishedReport['exactValues'] }) {
  if (reading.value === null) return 'ثبت نشده'
  const exact = exactValues.get(reading)
  return exact === undefined ? 'مقدار دقیق در دسترس نیست' : <bdi dir="ltr">{publishedValue(exact)}</bdi>
}

function EvidenceTable({ caption, metrics, exactValues, charts }: {
  caption: string; metrics: readonly Metric[]; exactValues: PublishedReport['exactValues']; charts: readonly ChartSpec[]
}) {
  return <div className="didrah-morning-report__table didrah-scrollbar" role="region" aria-label={caption} tabIndex={0}>
    <table>
      <caption>{caption}</caption>
      <thead><tr><th scope="col">شاخص</th><th scope="col">حوزه و تفکیک</th><th scope="col">تاریخ داده</th>
        <th scope="col">مقدار</th><th scope="col">مرجع شواهد</th></tr></thead>
      <tbody>{metrics.map((metric, index) => {
        const chart = charts.find(chart => chart.measureRef === metric.kpi_id && chart.scopeRef === metric.entity_id && !metric.dim)
        return <tr key={index}>
          <th scope="row">{chart?.titleFa ?? <bdi>{metric.kpi_id}</bdi>}</th>
          <td><bdi>{metric.entity_id}</bdi>{metric.dim && <> · <bdi>{metric.dim}</bdi></>}</td>
          <td><time dateTime={metric.kpi_date}>{fullDate(metric.kpi_date)}</time></td>
          <td><Value reading={metric} exactValues={exactValues} />{chart?.unit && <> <bdi>{chart.unit}</bdi></>}</td>
          <td className="didrah-morning-report__query">{metric.query_id ? <bdi>{metric.query_id}</bdi> : '—'}</td>
        </tr>
      })}</tbody>
    </table>
  </div>
}
