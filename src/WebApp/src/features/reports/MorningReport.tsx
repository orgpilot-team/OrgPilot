import { useEffect, useRef, useState } from 'react'
import { Button } from 'antd'
import { CommentOutlined } from '@ant-design/icons'
import { useAssistantPanel } from '../../app/shell/assistant-panel-context'
import { usePresentationContext } from '../../shared/session/PresentationContext'
import { maxReportSelectedText, reportAssistantParams } from './report-assistant-context'
import type { ChartSpec } from '../../shared/api/account-contract'
import type { PublishedReport, ReportReadAccess } from '../../shared/api/published-report-api'
import { chartCategoryDate, fullDate } from '../../shared/design-system/patterns/reference-date-format'
import { ProductCharts } from '../../shared/visualization/charts/ProductCharts'
import { confidenceLabel, publicationDate, publishedValue, versionLabel } from './report-format'
import { metricMatchesChart, reportIndicatorGroups } from './report-indicators'
import type { IndicatorGroup } from './report-indicators'
import { readReportCatalog, reportCatalogKey } from './report-catalog'
import type { ReportCatalog } from './report-catalog'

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
const effectLabel = {
  improved: 'بهبود یافته', worsened: 'بدتر شده', no_change: 'بدون تغییر', too_early: 'هنوز برای ارزیابی زود است',
} as const

function metricTitle(metric: { kpi_id?: string; entity_id?: string; dim?: string }, charts: readonly ChartSpec[]) {
  return charts.find(chart => chart.measureRef === metric.kpi_id && chart.scopeRef === metric.entity_id &&
    !metric.dim)?.titleFa
}

function MetricName({ metric, charts }: {
  metric: { kpi_id?: string; entity_id?: string; dim?: string }; charts: readonly ChartSpec[]
}) {
  const title = metricTitle(metric, charts)
  return title || (metric.kpi_id ? <bdi>{metric.kpi_id}</bdi> : 'شاخص مشخص نشده')
}

const emptyCatalog: ReportCatalog = new Map()
const windowLabel: Readonly<Record<string, string>> = {
  day: 'روزانه', history: 'تجمعی', rolling7: 'هفت‌روزه', rolling30: 'سی‌روزه',
  'month-to-date': 'ماه تا تاریخ مرجع',
}

export function MorningReport({ report, date, access }: { report: PublishedReport; date: string; access: ReportReadAccess }) {
  const { version, presentation: { content, charts, unavailableCharts } } = report.view
  const { openAssistant } = useAssistantPanel()
  const { capabilities, readSuspended } = usePresentationContext()
  const canAnalyze = capabilities.includes('assistant') && !readSuspended
  const article = useRef<HTMLElement>(null)
  const [selection, setSelection] = useState<{ text: string; left: number; top: number }>()
  useEffect(() => {
    function readSelection() {
      const selected = window.getSelection()
      const root = article.current
      const text = selected?.toString().trim()
      if (!canAnalyze || !root || !selected || selected.isCollapsed || !text || text.length > maxReportSelectedText ||
        !root.contains(selected.anchorNode) || !root.contains(selected.focusNode)) {
        setSelection(undefined)
        return
      }
      const rect = selected.getRangeAt(0).getBoundingClientRect()
      if (rect.bottom < 0 || rect.top > window.innerHeight) {
        setSelection(undefined)
        return
      }
      setSelection({ text, left: Math.max(8, Math.min(rect.left, window.innerWidth - 190)),
        top: Math.max(8, Math.min(rect.bottom + 6, window.innerHeight - 44)) })
    }
    document.addEventListener('selectionchange', readSelection)
    window.addEventListener('scroll', readSelection, true)
    window.addEventListener('resize', readSelection)
    return () => {
      document.removeEventListener('selectionchange', readSelection)
      window.removeEventListener('scroll', readSelection, true)
      window.removeEventListener('resize', readSelection)
    }
  }, [canAnalyze, version.versionRef])

  function analyze(text?: string) {
    if (!canAnalyze) return
    openAssistant(reportAssistantParams(version, text))
    window.getSelection()?.removeAllRanges()
    setSelection(undefined)
  }
  const [catalogRead, setCatalogRead] = useState<{ report: PublishedReport; access: ReportReadAccess; value: ReportCatalog }>()
  useEffect(() => {
    const controller = new AbortController()
    void readReportCatalog(access, report, controller.signal).then(value => {
      if (!controller.signal.aborted) setCatalogRead({ report, access, value })
    }).catch(() => { /* Report content remains available. */ })
    return () => controller.abort()
  }, [access, report])
  const catalog = catalogRead?.report === report && catalogRead.access === access ? catalogRead.value : emptyCatalog
  const indicators = reportIndicatorGroups(content.numbers, charts, version.dataThrough)
  const chartsByFinding = new Map<Finding, IndicatorGroup[]>()
  for (const finding of content.items) {
    const metric = content.numbers.find(row => row.kpi_id === finding.kpi_id && row.entity_id === finding.entity_id &&
      row.dim === finding.dim && row.kpi_date === finding.kpi_date)
    if (metric) chartsByFinding.set(finding, indicators.filter(group => group.chart &&
      metricMatchesChart(metric, group.chart, version.dataThrough)))
  }

  const prose = content.text_fa.trim()
  const openItems = content.open_items ?? []
  const followups = content.decision_followups ?? []
  return <article ref={article} className="didrah-morning-report" aria-labelledby="didrah-morning-report-title">
    {canAnalyze && selection && <div className="didrah-report-selection-action"
      style={{ left: selection.left, top: selection.top }}>
      <Button type="primary" size="small" icon={<CommentOutlined aria-hidden />}
        onMouseDown={event => event.preventDefault()} onClick={() => analyze(selection.text)}>
        تحلیل با دستیار
      </Button>
    </div>}
    <header className="didrah-morning-report__section didrah-morning-report__opening">
      <div className="didrah-morning-report__masthead">
        <div>
          <p className="didrah-morning-report__eyebrow">گزارش روزانهٔ مدیریت</p>
          <h2 id="didrah-morning-report-title">گزارش صبحگاهی</h2>
          <time className="didrah-morning-report__date" dateTime={date}>{fullDate(date)}</time>
        </div>
        <div className="didrah-morning-report__header-actions">
          <span className="didrah-morning-report__version" data-version={version.versionKind}>
            {versionLabel(version.versionKind)}
          </span>
          {canAnalyze && <Button icon={<CommentOutlined aria-hidden />} onClick={() => analyze()}>
            گفت‌وگو دربارهٔ گزارش
          </Button>}
        </div>
      </div>
      <dl className="didrah-morning-report__meta">
        <div><dt>زمان انتشار</dt><dd><time dateTime={version.publishedAt}>{publicationDate(version.publishedAt)}</time></dd></div>
        <div><dt>داده‌ها تا</dt><dd><time dateTime={version.dataThrough}>{fullDate(version.dataThrough)}</time></dd></div>
      </dl>
      <dl className="didrah-morning-report__overview">
        <div><dt>یافته‌های گزارش</dt><dd>{integer.format(content.items.length)}</dd></div>
        <div><dt>موارد باز</dt><dd>{content.open_items === undefined ? '—' : integer.format(openItems.length)}</dd></div>
        <div><dt>مسائل داده</dt><dd>{integer.format(content.data_issues.length)}</dd></div>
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
      <div className="didrah-morning-report__section-heading">
        <h3 id="didrah-report-findings">یافته‌های مهم</h3>
        <span className="didrah-morning-report__muted">{integer.format(content.items.length)} مورد</span>
      </div>
      {content.items.length === 0 ? <p className="didrah-morning-report__muted">یافته‌ای در این گزارش ثبت نشده است.</p> :
        <ol className="didrah-morning-report__findings" role="list">
          {content.items.map(item => <li key={item.item_id} className="didrah-morning-report__finding">
            <FindingSection finding={item} exactValues={report.exactValues} relatedIndicators={chartsByFinding.get(item) ?? []}
              metrics={content.numbers} allCharts={charts} />
          </li>)}
        </ol>}
    </section>

    {(indicators.length > 0 || unavailableCharts.length > 0) &&
      <section className="didrah-morning-report__section" aria-labelledby="didrah-report-indicators">
        <h3 id="didrah-report-indicators">شاخص‌ها و شواهد گزارش</h3>
        <p className="didrah-morning-report__muted">
          هر نمودار کنار مقادیر دارای شواهد مشترک نمایش داده می‌شود. جزئیات فنی هر شاخص جداگانه قابل مشاهده است.
        </p>
        <div className="didrah-morning-report__indicator-list">
          {indicators.map(group => <IndicatorCard key={group.key} group={group} catalog={catalog}
            cutoff={version.dataThrough} exactValues={report.exactValues} />)}
        </div>
        {unavailableCharts.length > 0 && <ProductCharts charts={[]} unavailable={unavailableCharts} requireExactPlot />}
      </section>}

    {(content.open_items !== undefined || content.decision_followups !== undefined) &&
      <section className="didrah-morning-report__section" aria-labelledby="didrah-report-followup">
        <h3 id="didrah-report-followup">موارد باز و پیگیری تصمیم‌ها</h3>
        <div className="didrah-morning-report__followups">
          {content.open_items !== undefined && <div className="didrah-morning-report__subpanel">
            <h4>موارد باز</h4>
            {openItems.length === 0 ? <p className="didrah-morning-report__muted">مورد بازی ثبت نشده است.</p> :
              <ul className="didrah-morning-report__followup-list">
                {openItems.map((item, index) => <li key={index}>
                  <strong><MetricName metric={item} charts={charts} /></strong>
                  <p className="didrah-morning-report__muted">
                    {item.entity_id && <bdi>{item.entity_id}</bdi>}
                    {item.dim && <> · <bdi>{item.dim}</bdi></>}
                    {item.since_day !== undefined && <> · از روز {integer.format(item.since_day)}</>}
                  </p>
                </li>)}
              </ul>}
          </div>}
          {content.decision_followups !== undefined && <div className="didrah-morning-report__subpanel">
            <h4>اثر تصمیم‌های قبلی</h4>
            {followups.length === 0 ? <p className="didrah-morning-report__muted">پیگیری تصمیمی ثبت نشده است.</p> :
              <ul className="didrah-morning-report__followup-list">
                {followups.map((item, index) => <li key={index}>
                  <div className="didrah-morning-report__finding-title">
                    <strong><MetricName metric={item} charts={charts} /></strong>
                    {item.effect_direction && <span className="didrah-morning-report__status">
                      {effectLabel[item.effect_direction]}
                    </span>}
                  </div>
                  {item.detail_fa && <p>{item.detail_fa}</p>}
                  {(item.entity_id || item.decision_id) && <p className="didrah-morning-report__muted">
                    {item.entity_id && <bdi>{item.entity_id}</bdi>}
                    {item.decision_id && <> · مرجع تصمیم <bdi>{item.decision_id}</bdi></>}
                  </p>}
                </li>)}
              </ul>}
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

function FindingSection({ finding, relatedIndicators, exactValues, metrics, allCharts }: {
  finding: Finding
  relatedIndicators: readonly IndicatorGroup[]
  exactValues: PublishedReport['exactValues']
  metrics: readonly Metric[]
  allCharts: readonly ChartSpec[]
}) {
  const evidence = finding.evidence ?? []
  const publishedMetric = metrics.find(metric => metric.kpi_id === finding.kpi_id && metric.entity_id === finding.entity_id &&
    metric.dim === finding.dim && metric.kpi_date === finding.kpi_date && metric.query_id)
  return <div className="didrah-morning-report__analysis">
    <div>
      <div className="didrah-morning-report__finding-title">
        <h4>{finding.title_fa || metricTitle(finding, allCharts) || 'یافتهٔ گزارش'}</h4>
        <span className="didrah-morning-report__status" data-status={finding.status}>{findingStatus[finding.status]}</span>
      </div>
      <div className="didrah-morning-report__reading">
        <span className="didrah-morning-report__muted">مقدار ثبت‌شده</span>
        <strong><Value reading={finding} exactValues={exactValues} /></strong>
        {relatedIndicators[0]?.chart?.unit && <bdi>{relatedIndicators[0].chart.unit}</bdi>}
      </div>
      <dl className="didrah-morning-report__meta">
        <div><dt>شاخص</dt><dd><MetricName metric={finding} charts={allCharts} /></dd></div>
        <div><dt>حوزه</dt><dd><bdi>{finding.entity_id}</bdi></dd></div>
        <div><dt>مالک پیگیری</dt><dd><bdi>{finding.owner_manager_id}</bdi></dd></div>
        <div><dt>تاریخ مشاهده</dt><dd><time dateTime={finding.kpi_date}>{fullDate(finding.kpi_date)}</time></dd></div>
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
      {finding.decision_card && <p className="didrah-morning-report__decision-note">
        پیشنهاد تصمیم در این گزارش ثبت شده است.
      </p>}
      {(evidence.length > 0 || publishedMetric) && <details className="didrah-morning-report__evidence">
        <summary>جزئیات شواهد یافته</summary>
        <EvidenceTable caption="شواهد یافته" metrics={evidence.length > 0 ? evidence : publishedMetric ? [publishedMetric] : []}
          exactValues={exactValues} charts={allCharts} />
      </details>}
      {relatedIndicators.map(group => <a key={group.key} href={'#didrah-report-' + group.key}>
        مشاهدهٔ نمودار مرتبط با این یافته
      </a>)}
    </div>

  </div>
}

function IndicatorCard({ group, catalog, cutoff, exactValues }: {
  group: IndicatorGroup
  catalog: ReportCatalog
  cutoff: string
  exactValues: PublishedReport['exactValues']
}) {
  const { chart, metrics } = group
  const definition = catalog.get(reportCatalogKey(group.scopeId, group.kpiId))
  const title = chart?.titleFa || definition?.label || 'شاخص بدون عنوان فارسی'
  const unit = chart?.unit || definition?.unit
  const categories = chart?.categories ?? []
  const first = categories.at(0)
  const last = categories.at(-1)
  const timeSeries = chart?.type === 'line' && first && last &&
    /^\d{4}-\d{2}-\d{2}$/.test(first.id) && /^\d{4}-\d{2}-\d{2}$/.test(last.id)
  const period = definition && windowLabel[definition.window]
  return <section id={'didrah-report-' + group.key} className="didrah-morning-report__indicator"
    aria-labelledby={'didrah-report-title-' + group.key}>
    <h4 id={'didrah-report-title-' + group.key}>{title}</h4>
    <div className="didrah-morning-report__indicator-content" data-with-chart={Boolean(chart)}>
      <div className="didrah-morning-report__indicator-summary">
        <h5>معرفی شاخص</h5>
        {definition ? <p>{definition.label}{period ? ' · بازهٔ محاسبه: ' + period : ''}</p>
          : chart ? <p>{chart.titleFa}؛ عنوان و واحد از مشخصات نمودار منتشرشده گرفته شده‌اند.</p>
            : <p className="didrah-morning-report__muted">نام و تعریف فارسی شاخص در منابع قابل دسترس این نسخه موجود نیست.</p>}
        {unit && <p className="didrah-morning-report__muted">واحد اندازه‌گیری: <bdi>{unit}</bdi></p>}
        <h5>مقادیر ثبت‌شده در گزارش</h5>
        {metrics.length > 0 ? <ul className="didrah-morning-report__observations">
          {metrics.map((metric, index) => <li key={index}>
            <strong><Value reading={metric} exactValues={exactValues} /></strong>
            {metric.value !== null && unit && <bdi>{unit}</bdi>}
            <span><time dateTime={metric.kpi_date}>{fullDate(metric.kpi_date)}</time>
              {metric.dim && <> · <bdi>{metric.dim}</bdi></>}</span>
          </li>)}
        </ul> : <p className="didrah-morning-report__muted">مقدار متناظر با شواهد مشترک در جدول گزارش ثبت نشده است؛ داده‌های نمودار مستقل هستند.</p>}
        {chart?.targetLine ? <p>هدف نمودار: <bdi>{chart.targetLine.displayText ?? publishedValue(chart.targetLine.value)}</bdi>
          {' '}<bdi>{chart.targetLine.unit}</bdi></p>
          : definition?.target != null && metrics.length > 0 && metrics.every(metric => !metric.dim &&
            metric.kpi_date === cutoff) ? <p>هدف شاخص در تاریخ مرجع: <bdi>{publishedValue(definition.target)}</bdi>
              {' '}<bdi>{definition.unit}</bdi></p> : null}
        {!chart && <p className="didrah-morning-report__muted">نمودار مرتبط با شواهد این مقادیر در این نسخه منتشر نشده است.</p>}
      </div>
      {chart && <div className="didrah-morning-report__indicator-chart">
        <h5>راهنمای نمودار</h5>
        <p>{timeSeries && first && last
          ? <>روند {chart.titleFa} از {fullDate(first.id)} تا {fullDate(last.id)}.</>
          : chart.type === 'line' ? <>تغییرات {chart.titleFa} در دسته‌های نمایش‌داده‌شده.</>
            : <>نمایش {chart.titleFa} به تفکیک {integer.format(categories.length)} دسته.</>}
          {' '}{chart.unit && <>واحد: <bdi>{chart.unit}</bdi>.</>}
        </p>
        {chart.series.length > 1 && <p>سری‌ها: {chart.series.map(series => series.labelFa).join('، ')}</p>}
        <ProductCharts charts={[chart]} unavailable={[]} requireExactPlot formatCategory={chartCategoryDate} />
      </div>}
    </div>
    <details className="didrah-morning-report__evidence">
      <summary>جزئیات فنی و شواهد شاخص</summary>
      <dl className="didrah-morning-report__meta">
        <div><dt>شناسهٔ شاخص</dt><dd><bdi>{group.kpiId}</bdi></dd></div>
        <div><dt>شناسهٔ حوزه</dt><dd><bdi>{group.scopeId}</bdi></dd></div>
        {chart && <div><dt>مرجع نمودار</dt><dd><bdi>{chart.chartId}</bdi></dd></div>}
      </dl>
      {metrics.length > 0 && <EvidenceTable caption="مقادیر و مراجع ثبت‌شده" metrics={metrics}
        exactValues={exactValues} charts={chart ? [chart] : []} />}
    </details>
  </section>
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
